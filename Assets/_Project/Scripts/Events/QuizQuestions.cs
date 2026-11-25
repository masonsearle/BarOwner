using BarOwner.Localization;
namespace BarOwner.Events
{
    /// <summary>A pub quiz question: three choices, which is right, and how hard (0 easy .. 1 fiendish).</summary>
    public readonly struct QuizQuestion
    {
        public readonly string Text;
        public readonly string[] Choices;
        public readonly int Answer;
        public readonly float Difficulty;

        public QuizQuestion(string text, string a, string b, string c, int answer, float difficulty)
        {
            Text = text;
            Choices = new[] { a, b, c };
            Answer = answer;
            Difficulty = difficulty;
        }
    }

    /// <summary>General-knowledge questions for quiz night (add more freely: the quiz picks at random).</summary>
    public static class QuizQuestions
    {
        public static readonly QuizQuestion[] All =
        {
            new(Loc.T("What is the capital of Australia?"), "Sydney", "Canberra", "Melbourne", 1, 0.5f),
            new(Loc.T("How many players does a football team have on the pitch?"), "10", "11", "12", 1, 0.1f),
            new(Loc.T("Which planet is known as the Red Planet?"), "Mars", "Venus", "Jupiter", 0, 0.15f),
            new(Loc.T("What is the largest ocean on Earth?"), "Atlantic", "Indian", "Pacific", 2, 0.25f),
            new(Loc.T("How many sides does a hexagon have?"), "5", "6", "8", 1, 0.15f),
            new(Loc.T("Which gas do plants take in from the air?"), "Oxygen", Loc.T("Carbon dioxide"), "Nitrogen", 1, 0.25f),
            new(Loc.T("What's the highest score with three darts?"), "150", "180", "200", 1, 0.2f),
            new(Loc.T("What is the chemical symbol for gold?"), "Au", "Ag", "Gd", 0, 0.4f),
            new(Loc.T("Which is the longest river in the UK?"), "Thames", "Severn", "Trent", 1, 0.5f),
            new(Loc.T("How many pints are in a UK gallon?"), "6", "8", "10", 1, 0.35f),
            new(Loc.T("What is the highest mountain in Wales?"), "Snowdon", Loc.T("Ben Nevis"), Loc.T("Scafell Pike"), 0, 0.35f),
            new(Loc.T("Which city is home to the Eiffel Tower?"), "Rome", "Paris", "Madrid", 1, 0.05f),
            new(Loc.T("How long is a football match in normal time?"), Loc.T("80 minutes"), Loc.T("90 minutes"), Loc.T("100 minutes"), 1, 0.1f),
            new(Loc.T("Who wrote Romeo and Juliet?"), Loc.T("Charles Dickens"), Loc.T("William Shakespeare"), Loc.T("Jane Austen"), 1, 0.15f),
            new(Loc.T("What is the smallest prime number?"), "0", "1", "2", 2, 0.5f),
            new(Loc.T("How many days are in a leap year?"), "364", "365", "366", 2, 0.1f),
            new(Loc.T("How many points is the black worth in snooker?"), "5", "6", "7", 2, 0.35f),
            new(Loc.T("At what temperature does water freeze, in Celsius?"), "0", "32", "100", 0, 0.1f),
            new(Loc.T("Which is the largest planet in the solar system?"), "Saturn", "Jupiter", "Neptune", 1, 0.25f),
            new(Loc.T("How many strings does a standard guitar have?"), "4", "6", "8", 1, 0.2f),
            new(Loc.T("What's the main ingredient in guacamole?"), "Avocado", "Peas", "Cucumber", 0, 0.15f),
            new(Loc.T("In which year did the Second World War end?"), "1944", "1945", "1946", 1, 0.4f),
            new(Loc.T("What is the capital of Scotland?"), "Glasgow", "Edinburgh", "Aberdeen", 1, 0.2f),
            new(Loc.T("How many hearts does an octopus have?"), "1", "2", "3", 2, 0.75f),
            new(Loc.T("What is the hardest natural substance?"), "Diamond", "Quartz", "Granite", 0, 0.2f),
            new(Loc.T("In which sport is a score of zero called 'love'?"), "Tennis", "Golf", "Cricket", 0, 0.15f),
            new(Loc.T("How many continents are there?"), "5", "6", "7", 2, 0.25f),
            new(Loc.T("Which metal is liquid at room temperature?"), "Mercury", "Lead", "Tin", 0, 0.4f),
            new(Loc.T("What does a thermometer measure?"), "Pressure", "Temperature", "Humidity", 1, 0.05f),
            new(Loc.T("In which city would you find Big Ben?"), "London", "Manchester", "York", 0, 0.05f),
            new(Loc.T("What is the square root of 81?"), "7", "8", "9", 2, 0.25f),
            new(Loc.T("What is the largest mammal?"), Loc.T("African elephant"), Loc.T("Blue whale"), "Giraffe", 1, 0.25f),
            new(Loc.T("How many legs does a spider have?"), "6", "8", "10", 1, 0.15f),
            new(Loc.T("What is the currency of Japan?"), "Yuan", "Won", "Yen", 2, 0.3f),
            new(Loc.T("Which vitamin does your skin make from sunlight?"), Loc.T("Vitamin C"), Loc.T("Vitamin D"), Loc.T("Vitamin K"), 1, 0.4f),
            new(Loc.T("How many players are in a rugby union team on the pitch?"), "13", "15", "11", 1, 0.5f),
            new(Loc.T("What is the capital of Canada?"), "Toronto", "Ottawa", "Vancouver", 1, 0.5f),
            new(Loc.T("Which organ pumps blood round the body?"), "Liver", "Heart", "Lungs", 1, 0.05f),
            new(Loc.T("How many sides does a 50p coin have?"), "6", "7", "8", 1, 0.5f),
            new(Loc.T("What do bees make?"), "Honey", "Milk", "Silk", 0, 0.05f),
            new(Loc.T("Which ocean lies between Europe and North America?"), "Atlantic", "Pacific", "Arctic", 0, 0.2f),
            new(Loc.T("What is 12 times 12?"), "124", "144", "164", 1, 0.2f),
            new(Loc.T("In which country are the pyramids of Giza?"), "Mexico", "Egypt", "Peru", 1, 0.1f),
            new(Loc.T("What is the tallest animal?"), "Giraffe", "Elephant", "Ostrich", 0, 0.05f),
            new(Loc.T("Which planet is closest to the Sun?"), "Venus", "Mercury", "Earth", 1, 0.3f),
            new(Loc.T("What is the national flower of Wales?"), "Daffodil", "Rose", "Thistle", 0, 0.4f),
            new(Loc.T("How many bits are in a byte?"), "4", "8", "16", 1, 0.4f),
            new(Loc.T("At what temperature does water boil at sea level, in Celsius?"), "90", "100", "110", 1, 0.1f),
            new(Loc.T("What colour do you get mixing blue and yellow?"), "Purple", "Green", "Orange", 1, 0.05f),
            new(Loc.T("How many minutes are in a day?"), "1,440", "1,240", "1,640", 0, 0.5f),
            new(Loc.T("Which is the smallest country in the UK by area?"), "Wales", Loc.T("Northern Ireland"), "Scotland", 1, 0.55f),
            new(Loc.T("How many holes are played in a standard round of golf?"), "9", "18", "24", 1, 0.2f),
        };
    }
}
