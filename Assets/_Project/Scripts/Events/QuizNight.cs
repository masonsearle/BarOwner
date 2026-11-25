using System.Collections.Generic;
using System.Text;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Games;
using BarOwner.Player;
using BarOwner.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using BarOwner.Localization;

namespace BarOwner.Events
{
    /// <summary>
    /// Quiz Night: two rounds of five questions, hosted at the mic stand. A player can host (E at the mic from 7pm:
    /// you see the answer and set the pace), otherwise it starts by itself at 8.30. Each group of customers is a team
    /// and answers by how clever (and sober) they are; any other players are a team too and answer on their own
    /// screens (1/2/3). Scores after each round, then the winners get the prize (the quiz's cost). If the players'
    /// team wins, the prize stays in the till.
    /// </summary>
    public class QuizNight : TonightShow
    {
        private enum Phase : byte { Waiting, Asking, Answering, Reveal, Interval, Final, Done }

        [SerializeField] private int rounds = 2;
        [SerializeField] private int questionsPerRound = 5;
        [SerializeField] private float answerSeconds = 15f;
        [SerializeField] private float autoStartHour = 20.5f;
        [SerializeField] private float hostFromHour = 19f;

        private const ulong NoHost = ulong.MaxValue;

        private readonly NetworkVariable<Phase> _phase = new();
        private readonly NetworkVariable<byte> _round = new(1);
        private readonly NetworkVariable<byte> _number = new(1);
        private readonly NetworkVariable<short> _question = new(-1);
        private readonly NetworkVariable<double> _phaseEnds = new();
        private readonly NetworkVariable<ulong> _host = new(NoHost);
        private readonly NetworkVariable<sbyte> _playersAnswer = new(-1);
        private readonly NetworkVariable<int> _playersScore = new();
        private readonly NetworkVariable<FixedString512Bytes> _table = new(); // scores, for boards and HUDs

        protected override ThemeNight Theme => ThemeNight.Quiz;

        // SERVER
        private class Team { public string Name; public int Score; public float Smarts; public int Answer = -1; public readonly List<Customer> Members = new(); }
        private readonly Dictionary<int, Team> _teams = new();
        private readonly List<int> _used = new();
        private bool _hosted;
        private float _enteredAt;

        private static readonly string[] TeamNames =
        {
            Loc.T("The Know-It-Ales"), Loc.T("Smarty Pints"), Loc.T("The Quizzards"), Loc.T("The Brains Trust"), Loc.T("Last Orders"), Loc.T("Half Cut Geniuses"),
            Loc.T("The Pint Glass Ceiling"), Loc.T("Table Six"), Loc.T("Quiz Pro Quo"), Loc.T("The Bar Flies"), Loc.T("Ale Einsteins"), Loc.T("Sofa So Good"),
        };

        private QuizQuestion Q => _question.Value >= 0 && _question.Value < QuizQuestions.All.Length ? QuizQuestions.All[_question.Value] : default;
        private bool LocalIsHost => NetworkManager != null && _host.Value == NetworkManager.LocalClientId;
        private float TimeLeft => Mathf.Max(0f, (float)(_phaseEnds.Value - Now));

        // ---------------------------------------------------------------- the stage (mic stand)

        public override string GetStagePrompt(PlayerInteractor interactor)
        {
            if (!IsTonight || !Serving || Minigame.IsOwnedBy(this)) return null;
            switch (_phase.Value)
            {
                case Phase.Waiting:
                    return Hour >= hostFromHour ? Loc.T("Host the quiz (start round 1)") : Loc.F("~Quiz night: starts from {0}pm (host it at the mic)", Mathf.FloorToInt(hostFromHour));
                case Phase.Done:
                    return Loc.T("~That's the quiz done for tonight");
                default:
                    if (LocalIsHost) return Loc.T("Back to hosting");
                    if (_host.Value == NoHost) return Loc.T("Take over as quizmaster");
                    return Loc.T("Play along with your team (answer with 1 / 2 / 3)");
            }
        }

        public override void StageInteract(PlayerInteractor interactor)
        {
            if (!IsTonight || !Serving) return;
            if (_phase.Value == Phase.Waiting && Hour >= hostFromHour) HostRpc();
            else if (_phase.Value != Phase.Done && _phase.Value != Phase.Waiting && _host.Value == NoHost) HostRpc();
            if (_phase.Value != Phase.Done) EnterMinigame();
        }

        [Rpc(SendTo.Server)]
        private void HostRpc(RpcParams rpcParams = default)
        {
            if (!IsTonight || _host.Value != NoHost) return;
            _host.Value = rpcParams.Receive.SenderClientId;
            _hosted = true;
            if (_phase.Value == Phase.Waiting) ServerBegin();
        }

        [Rpc(SendTo.Server)]
        private void NextRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != _host.Value) return;
            if (_phase.Value == Phase.Asking) ServerStartAnswering();
            else if (_phase.Value == Phase.Reveal || _phase.Value == Phase.Interval) ServerAdvance();
        }

        [Rpc(SendTo.Server)]
        private void AnswerRpc(sbyte choice, RpcParams rpcParams = default)
        {
            if (_phase.Value != Phase.Answering || rpcParams.Receive.SenderClientId == _host.Value) return;
            if (choice < 0 || choice > 2) return;
            _playersAnswer.Value = choice;
        }

        // ---------------------------------------------------------------- running the quiz (server)

        private void Update()
        {
            MinigameUpdate();
            if (!IsServer || !IsSpawned) return;
            if (!IsTonight)
            {
                if (_phase.Value != Phase.Waiting) ServerReset();
                return;
            }
            if (_host.Value != NoHost && !NetworkManager.ConnectedClients.ContainsKey(_host.Value)) _host.Value = NoHost;

            bool auto = _host.Value == NoHost;
            switch (_phase.Value)
            {
                case Phase.Waiting:
                    if (Serving && Hour >= autoStartHour) ServerBegin();
                    break;
                case Phase.Asking:
                    if (auto && Now >= _phaseEnds.Value) ServerStartAnswering();
                    break;
                case Phase.Answering:
                    ServerTeamsThink();
                    if (Now >= _phaseEnds.Value) ServerReveal();
                    break;
                case Phase.Reveal:
                case Phase.Interval:
                    if (Now >= _phaseEnds.Value) ServerAdvance();
                    break;
                case Phase.Final:
                    if (Now >= _phaseEnds.Value) _phase.Value = Phase.Done;
                    break;
            }
        }

        private void ServerReset()
        {
            _phase.Value = Phase.Waiting;
            _host.Value = NoHost;
            _hosted = false;
            _teams.Clear();
            _used.Clear();
            _playersScore.Value = 0;
            _table.Value = default;
        }

        private void ServerBegin()
        {
            ServerBuildTeams();
            _round.Value = 1;
            _number.Value = 0;
            DayClock()?.ServerAnnounce(Loc.F("QUIZ NIGHT! {0} team{1} in{2}. Round 1!", _teams.Count, (_teams.Count == 1 ? "" : "s"), (_host.Value != NoHost ? Loc.T(", hosted by the landlord") : "")), 4f);
            ServerNextQuestion();
        }

        private static Day.DayClock DayClock() => Day.DayClock.Instance;

        /// <summary>Every group of mates (or person on their own) in the pub is a team.</summary>
        private void ServerBuildTeams()
        {
            var nameRng = new System.Random(DayClock() != null ? DayClock().Day : 0);
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || c.State == CustomerState.Leaving || c.State == CustomerState.Arriving) continue;
                int key = c.GroupId != 0 ? c.GroupId : -(int)c.NetworkObjectId - 1;
                if (!_teams.TryGetValue(key, out var team))
                {
                    team = new Team { Name = TeamNames[(_teams.Count + nameRng.Next(TeamNames.Length)) % TeamNames.Length] };
                    _teams[key] = team;
                }
                if (!team.Members.Contains(c)) team.Members.Add(c); // (called again each question: latecomers join in)
            }
            foreach (var t in _teams.Values)
            {
                float sum = 0f;
                foreach (var m in t.Members) sum += Brains(m);
                t.Smarts = sum / Mathf.Max(1, t.Members.Count) + Mathf.Min(3, t.Members.Count - 1) * 0.05f;
            }
            ServerPublishTable();
        }

        private static float Brains(Customer c) => (c.Type switch
        {
            CustomerType.Pensioner => 0.7f, CustomerType.OfficeWorker => 0.65f, CustomerType.Student => 0.6f,
            CustomerType.Local => 0.55f, CustomerType.SportsFan => 0.45f, _ => 0.35f,
        }) - c.Drunkenness * 0.3f;

        private void ServerNextQuestion()
        {
            ServerBuildTeams(); // anyone who's come in since joins their mates' team (or makes their own)
            _number.Value++;
            int pick;
            int tries = 0;
            do { pick = Random.Range(0, QuizQuestions.All.Length); } while (_used.Contains(pick) && ++tries < 50);
            _used.Add(pick);
            _question.Value = (short)pick;
            _playersAnswer.Value = -1;
            foreach (var t in _teams.Values) t.Answer = -1;
            _phase.Value = Phase.Asking;
            _phaseEnds.Value = Now + 6.0;
        }

        private void ServerStartAnswering()
        {
            _phase.Value = Phase.Answering;
            _phaseEnds.Value = Now + answerSeconds;
            foreach (var t in _teams.Values) foreach (var m in t.Members) if (m != null) m.ServerQuizWriting(true);
        }

        /// <summary>
        /// Teams confer out loud (a guess here and there, cleverer teams guessing nearer the truth) and settle on an
        /// answer partway through the timer, which one of them calls out.
        /// </summary>
        private void ServerTeamsThink()
        {
            float elapsed = answerSeconds - TimeLeft;
            foreach (var t in _teams.Values)
            {
                if (t.Answer >= 0 || elapsed < 3f + (1f - t.Smarts) * 6f) continue;
                float chance = Mathf.Clamp(t.Smarts + 0.35f - Q.Difficulty * 0.8f, 0.1f, 0.95f);
                t.Answer = Random.value < chance ? Q.Answer : (Q.Answer + Random.Range(1, 3)) % 3;
                if (Random.value < 0.6f) Say(t, Pick(Settled), t.Answer);
            }
            // Conferring: every so often someone on a team that hasn't decided floats a guess.
            if (Time.time < _nextConfer || _teams.Count == 0) return;
            _nextConfer = Time.time + Random.Range(0.9f, 1.8f);
            var undecided = new List<Team>();
            foreach (var t in _teams.Values) if (t.Answer < 0 && t.Members.Count > 0) undecided.Add(t);
            if (undecided.Count == 0) return;
            var team = undecided[Random.Range(0, undecided.Count)];
            int guess = Random.value < Mathf.Clamp01(team.Smarts + 0.2f - Q.Difficulty * 0.5f) ? Q.Answer : Random.Range(0, 3);
            Say(team, Pick(team.Members.Count > 1 ? Confer : Alone), guess);
        }

        private float _nextConfer;

        private static readonly string[] Confer = { Loc.T("Is it {0}?"), Loc.T("I reckon {0}."), Loc.T("Pretty sure it's {0}."), Loc.T("No idea... {0}?"), Loc.T("{0}, surely?"), Loc.T("My nan would know. {0}?") };
        private static readonly string[] Alone = { Loc.T("Hmm. {0}?"), Loc.T("Going with {0}."), Loc.T("Must be {0}.") };
        private static readonly string[] Settled = { Loc.T("Put {0}!"), Loc.T("Write down {0}."), Loc.T("{0}. Final answer."), Loc.T("Go on then, {0}.") };

        /// <summary>One of the team (at random) says a line with one of the choices in it.</summary>
        private void Say(Team t, string format, int choice)
        {
            var alive = t.Members.FindAll(m => m != null && m.IsSpawned);
            if (alive.Count == 0) return;
            var q = Q;
            if (q.Choices == null || choice < 0 || choice >= q.Choices.Length) return;
            var who = alive[Random.Range(0, alive.Count)];
            who.ServerGameLine(string.Format(format, q.Choices[choice]));
            who.ServerQuizConfer(); // leans in to whisper it (Quiz_Confer)
        }

        private static string Pick(string[] lines) => lines[Random.Range(0, lines.Length)];

        private void ServerReveal()
        {
            int reactions = 0;
            foreach (var t in _teams.Values)
            {
                if (t.Answer < 0) { float chance = Mathf.Clamp(t.Smarts + 0.2f - Q.Difficulty * 0.8f, 0.1f, 0.9f); t.Answer = Random.value < chance ? Q.Answer : (Q.Answer + 1) % 3; }
                bool right = t.Answer == Q.Answer;
                if (right) t.Score++;
                foreach (var m in t.Members) if (m != null) m.ServerQuizWriting(false);
                // A cheer or a groan from each table (not all at once in a packed pub).
                if (reactions < 6 && Random.value < 0.75f)
                {
                    var alive = t.Members.FindAll(m => m != null && m.IsSpawned);
                    if (alive.Count == 0) continue;
                    reactions++;
                    string theirs = Q.Choices != null && t.Answer < Q.Choices.Length ? Q.Choices[t.Answer] : "that";
                    alive[Random.Range(0, alive.Count)].ServerCrowdReact(right,
                        right ? (Random.value < 0.5f ? Loc.T("YES! Told you!") : Loc.F("{0}! Get in!", theirs)) : (Random.value < 0.5f ? Loc.F("Ugh, we put {0}.", theirs) : Loc.T("I SAID that! Why didn't we put it?")));
                }
            }
            bool playersRight = _playersAnswer.Value == Q.Answer;
            if (playersRight) _playersScore.Value++;
            ServerPublishTable();
            _phase.Value = Phase.Reveal;
            _phaseEnds.Value = Now + (_host.Value == NoHost ? 6.0 : 12.0);
            if (Q.Difficulty > 0.55f && Random.value < 0.6f) ServerCrowd(false, Random.value < 0.5f ? Loc.T("Never! I'd have said...") : Loc.T("Knew it!"));
        }

        private void ServerAdvance()
        {
            if (_phase.Value == Phase.Reveal && _number.Value >= questionsPerRound)
            {
                if (_round.Value >= rounds) { ServerFinal(); return; }
                _phase.Value = Phase.Interval;
                _phaseEnds.Value = Now + 25.0;
                DayClock()?.ServerAnnounce(Loc.F("End of round {0}! Get your drinks in.", _round.Value), 3f);
                return;
            }
            if (_phase.Value == Phase.Interval) { _round.Value++; _number.Value = 0; }
            ServerNextQuestion();
        }

        private void ServerFinal()
        {
            _phase.Value = Phase.Final;
            _phaseEnds.Value = Now + 20.0;
            Team best = null;
            foreach (var t in _teams.Values) if (best == null || t.Score > best.Score) best = t;
            bool playersWin = _playersScore.Value > (best != null ? best.Score : -1);
            int prize = ThemeNights.CostPence(ThemeNight.Quiz);
            if (playersWin)
            {
                DayClock()?.ServerAnnounce(Loc.F("The landlord's lot win the quiz with {0}! The prize stays in the till.", _playersScore.Value), 4f);
                Economy.BarTill.Instance?.ServerDeposit(prize, Schedule.StagePosition + Vector3.up * 2f);
                ServerCrowd(false, Loc.T("Fix! It's a fix!"));
            }
            else if (best != null)
            {
                DayClock()?.ServerAnnounce(Loc.F("{0} win the quiz with {1}! {2} prize!", best.Name, best.Score, Money.Format(prize)), 4f);
                foreach (var m in best.Members) if (m != null) m.ServerGameResult(won: true, againstPlayer: false);
                ServerCrowd(true, Loc.T("Well done!"));
            }
            // A good night either way; a hosted quiz goes down better.
            foreach (var t in _teams.Values)
                foreach (var m in t.Members)
                    if (m != null && m.IsSpawned) m.ServerAdjustMood(_hosted ? 0.06f : 0.03f, _hosted ? Loc.T("the landlord's quiz") : Loc.T("a good quiz"));
        }

        private void ServerPublishTable()
        {
            var list = new List<Team>(_teams.Values);
            list.Sort((x, y) => y.Score.CompareTo(x.Score));
            var sb = new StringBuilder();
            int shown = 0;
            foreach (var t in list)
            {
                if (++shown > 5) break;
                sb.Append(t.Name).Append(' ').Append(t.Score).Append('|');
            }
            if (_playersScore.Value > 0 || NetworkManager.ConnectedClients.Count > 1 || _host.Value == NoHost)
                sb.Append(Loc.T("The landlord's lot ")).Append(_playersScore.Value).Append('|');
            string s = sb.ToString();
            _table.Value = new FixedString512Bytes(s.Length > 500 ? s.Substring(0, 500) : s);
        }

        // ---------------------------------------------------------------- board + minigame (everyone)

        private string TableText(int maxLines)
        {
            var parts = _table.Value.ToString().Split('|');
            var sb = new StringBuilder();
            int n = 0;
            foreach (var p in parts)
            {
                if (p.Length == 0) continue;
                if (++n > maxLines) break;
                sb.Append(n).Append(". ").Append(p).Append('\n');
            }
            return sb.ToString();
        }

        private string ChoicesText(bool showAnswer, int highlight)
        {
            var q = Q;
            if (q.Choices == null) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < 3; i++)
            {
                bool right = showAnswer && i == q.Answer;
                bool mine = i == highlight;
                string c = right ? "#7fe07f" : mine ? "#ffd24d" : "#ffffff";
                sb.Append($"<color={c}>{(char)('A' + i)}) {q.Choices[i]}{(right ? "  <b>(right!)</b>" : "")}</color>   ");
            }
            return sb.ToString();
        }

        public override string BoardText
        {
            get
            {
                switch (_phase.Value)
                {
                    case Phase.Waiting: return Loc.F("<b>QUIZ NIGHT</b>\n<size=24>{0}</size>", (Hour >= hostFromHour ? Loc.T("Starting soon") : Loc.F("From {0}pm", Mathf.FloorToInt(hostFromHour))));
                    case Phase.Asking:
                    case Phase.Answering:
                        return Loc.F("<b>ROUND {0} · Q{1}</b>{2}\n<size=26>{3}</size>\n<size=22>{4}</size>", _round.Value, _number.Value, (_phase.Value == Phase.Answering ? $"   <size=24>{Mathf.CeilToInt(TimeLeft)}s</size>" : ""), Q.Text, ChoicesText(false, -1));
                    case Phase.Reveal: return $"<b>ANSWER</b>\n<size=24>{Q.Text}</size>\n<size=24>{ChoicesText(true, -1)}</size>";
                    case Phase.Interval: return Loc.F("<b>AFTER ROUND {0}</b>\n<size=22>{1}</size>", _round.Value, TableText(4));
                    case Phase.Final: return Loc.F("<b>FINAL SCORES</b>\n<size=22>{0}</size>", TableText(4));
                    default: return null;
                }
            }
        }

        private void EnterMinigame()
        {
            if (Minigame.IsOwnedBy(this) || !Minigame.Enter(this)) return;
            _enteredAt = Time.unscaledTime;
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(true);
        }

        private void LeaveMinigame()
        {
            Minigame.Exit(this);
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(false);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            if (Minigame.IsOwnedBy(this)) LeaveMinigame();
        }

        private void MinigameUpdate()
        {
            if (!Minigame.IsOwnedBy(this)) return;
            // (A moment's grace while the host request reaches the server.)
            bool settling = Time.unscaledTime - _enteredAt < 1.5f;
            if (!IsTonight || _phase.Value == Phase.Done || (_phase.Value == Phase.Waiting && !LocalIsHost && !settling)) { LeaveMinigame(); return; }
            var kb = Keyboard.current;
            bool input = kb != null && !GameMenus.AnyOpen;
            if (input && kb.tabKey.wasPressedThisFrame) { LeaveMinigame(); return; }

            if (input && LocalIsHost && (kb.spaceKey.wasPressedThisFrame || (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame))) NextRpc();
            if (input && !LocalIsHost && _phase.Value == Phase.Answering)
            {
                if (kb.digit1Key.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) AnswerRpc(0);
                if (kb.digit2Key.wasPressedThisFrame || kb.bKey.wasPressedThisFrame) AnswerRpc(1);
                if (kb.digit3Key.wasPressedThisFrame || kb.cKey.wasPressedThisFrame) AnswerRpc(2);
            }

            // Cameras: the host looks out over the room from the mic; the players' team looks at the host and the board.
            var schedule = Schedule;
            Vector3 stage = schedule.StagePosition;
            Vector3 out_ = schedule.AudienceDirection;
            if (LocalIsHost)
                MinigameCamera.Instance.Shot(stage + Vector3.up * 1.65f - out_ * 0.3f, stage + out_ * 4f + Vector3.up * 1.0f, 58f, 3f);
            else
                MinigameCamera.Instance.Shot(stage + out_ * 3.2f + Vector3.up * 1.6f + Vector3.Cross(Vector3.up, out_) * 0.8f, stage + Vector3.up * 1.9f, 48f, 3f);

            var hud = MinigameHud.Instance;
            if (hud == null) return;
            string header = Loc.F("<b>QUIZ NIGHT</b>  <size=22>Round {0} of {1} · Question {2} of {3}{4}</size>", _round.Value, rounds, _number.Value, questionsPerRound, (LocalIsHost ? Loc.T(" · you're the quizmaster") : ""));
            string body, hint;
            float meter = -1f;
            switch (_phase.Value)
            {
                case Phase.Asking:
                    body = $"<size=30>{Q.Text}</size>\n{ChoicesText(LocalIsHost, -1)}";
                    hint = LocalIsHost ? Loc.T("Read it out, then Space / LMB: start the clock · Tab: step away") : Loc.T("Get ready... · Tab: step away");
                    break;
                case Phase.Answering:
                    body = $"<size=30>{Q.Text}</size>\n{ChoicesText(LocalIsHost, LocalIsHost ? -1 : _playersAnswer.Value)}";
                    hint = LocalIsHost ? Loc.T("Teams are scribbling... · Tab: step away") : Loc.T("1 / 2 / 3 (or A / B / C): your team's answer · Tab: step away");
                    meter = TimeLeft / answerSeconds;
                    break;
                case Phase.Reveal:
                    body = $"<size=26>{Q.Text}</size>\n{ChoicesText(true, LocalIsHost ? -1 : _playersAnswer.Value)}\n<size=22>{TableText(5).Replace('\n', ' ')}</size>";
                    hint = LocalIsHost ? Loc.T("Space / LMB: next question · Tab: step away") : Loc.T("Tab: step away");
                    break;
                case Phase.Interval:
                case Phase.Final:
                    body = $"<size=26>{(_phase.Value == Phase.Final ? "FINAL SCORES" : $"After round {_round.Value}")}</size>\n<size=24>{TableText(6).Replace("\n", "   ")}</size>";
                    hint = LocalIsHost && _phase.Value == Phase.Interval ? Loc.T("Space / LMB: start the next round · Tab: step away") : Loc.T("Tab: back to the pub");
                    break;
                default:
                    body = Loc.T("The quiz is about to start...");
                    hint = Loc.T("Tab: step away");
                    break;
            }
            hud.Set(header, body, hint, meter, "TIME");
        }
    }
}
