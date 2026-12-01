namespace OledProtect.UI.Services
{
    // The right-click menu of the tray icon and the Werkmodus balloon. docs/GEDRAG.md rule 22: these stay as they
    // are while the quick panel merges Bescherming and Werkmodus into one row (rule 17); a test pins them.
    public static class TrayMenuTexts
    {
        public const string WorkMode = "Werkmodus (alles aan)";
        public const string Stars = "Sterren bekijken";
        public const string Flights = "Vliegtuigen bekijken";
        public const string Settings = "Instellingen openen";
        public const string Autostart = "Starten met Windows";
        public const string Quit = "Afsluiten";

        // The menu top to bottom; null is a separator line.
        public static readonly IReadOnlyList<string?> MenuOrder =
            [WorkMode, null, Stars, Flights, Settings, Autostart, null, Quit];

        public const string WorkModeOnTitle = "Werkmodus aan"; // followed by " tot HH:mm" when it has an end time
        public const string WorkModeOnText = "Alle schermen blijven aan.";
        public const string WorkModeOffTitle = "Werkmodus uit";
        public const string WorkModeOffText = "Inbrandbescherming is weer actief.";
    }
}
