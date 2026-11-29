using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Mirrors the Unity console to Logs/console_mirror.log so the code chat can read compile errors and runtime
    /// exceptions straight from the project folder instead of having them pasted in. Records each compile's result
    /// (errors and warnings in our own code, or "OK"), every error/exception/assert while editing or playing, and when
    /// play mode starts and stops. Capped at ~200 KB (older half dropped). Logs/ is never committed.
    /// </summary>
    [InitializeOnLoad]
    public static class ConsoleMirror
    {
        private static readonly string PathOut = Path.Combine("Logs", "console_mirror.log");
        private static readonly object Gate = new();
        private const int MaxBytes = 200_000;
        private static int _errorsThisCompile;

        static ConsoleMirror()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;
            CompilationPipeline.compilationStarted -= OnCompileStarted;
            CompilationPipeline.compilationStarted += OnCompileStarted;
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompiled;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished -= OnCompileFinished;
            CompilationPipeline.compilationFinished += OnCompileFinished;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        private static void OnCompileStarted(object _)
        {
            _errorsThisCompile = 0;
            Write("=== COMPILE started");
        }

        private static void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            foreach (var m in messages)
            {
                // Our own code only: package warnings are noise.
                if (m.file == null || !m.file.Replace('\\', '/').Contains("Assets/_Project")) continue;
                if (m.type == CompilerMessageType.Error) _errorsThisCompile++;
                else if (m.type != CompilerMessageType.Warning) continue;
                Write($"{(m.type == CompilerMessageType.Error ? "COMPILE ERROR" : "compile warning")} {m.message}");
            }
        }

        private static void OnCompileFinished(object _) =>
            Write(_errorsThisCompile == 0 ? "=== COMPILE OK" : $"=== COMPILE FAILED ({_errorsThisCompile} errors)");

        private static void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode) Write("=== PLAY started");
            else if (change == PlayModeStateChange.ExitingPlayMode) Write("=== PLAY stopped");
        }

        private static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Log || type == LogType.Warning) return;
            // First few stack lines are enough to find it.
            string shortStack = string.Join("\n    ", (stack ?? "").Split('\n'), 0, Math.Min(6, (stack ?? "").Split('\n').Length)).TrimEnd();
            Write($"{type.ToString().ToUpperInvariant()} {message}\n    {shortStack}");
        }

        private static void Write(string line)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory("Logs");
                    var info = new FileInfo(PathOut);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string text = File.ReadAllText(PathOut);
                        File.WriteAllText(PathOut, "(older lines dropped)\n" + text.Substring(text.Length / 2), Encoding.UTF8);
                    }
                    File.AppendAllText(PathOut, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n", Encoding.UTF8);
                }
                catch (IOException) { /* the file's busy: skip this line rather than spam the console */ }
            }
        }
    }
}
