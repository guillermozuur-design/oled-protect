namespace OledProtect.Features.TvSwitch
{
    /// <summary>Which screens are on, and switching between sets of screens (the Win32 display configuration).</summary>
    public interface IDisplayTopology
    {
        /// <summary>Every screen Windows sees on an output, on or off. Empty when it cannot be read.</summary>
        IReadOnlyList<DisplayTarget> GetTargets();

        /// <summary>
        /// Turns exactly these screens on and every other one off. Windows puts back the layout it remembers for
        /// this set of screens (positions, resolutions, main screen). False when Windows refused.
        /// </summary>
        bool ActivateOnly(IReadOnlyList<string> devicePaths);

        /// <summary>Last resort: every connected screen on, as an extended desktop. False when Windows refused.</summary>
        bool ExtendAll();

        /// <summary>
        /// Gives an active screen this resolution and refresh rate. With <paramref name="keep"/> Windows stores it
        /// for this set of screens; without, it lasts only until the next switch (so an unconfirmed mode that
        /// leaves the TV black is never what Windows comes back to). False when refused.
        /// </summary>
        bool SetMode(string devicePath, TvMode mode, bool keep);

        /// <summary>The mode an active screen has now; null when it is off or cannot be read.</summary>
        TvMode? GetCurrentMode(string devicePath);

        /// <summary>Every mode an active screen offers; empty when it is off.</summary>
        IReadOnlyList<TvMode> GetModes(string devicePath);
    }
}
