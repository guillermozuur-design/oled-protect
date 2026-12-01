using OledProtect.UI.Services;

namespace OledProtect.Tests.UI.Services
{
    // docs/GEDRAG.md rule 22: the right-click menu of the tray icon and the Werkmodus balloon stay as they were
    // before the quick panel merged Bescherming and Werkmodus (rule 17). TrayIconService builds both from these.
    public class TrayMenuTextsTests
    {
        [Fact]
        public void Rule22_TrayMenu_KeepsItsEntriesAndOrder()
        {
            Assert.Equal(
                ["Werkmodus (alles aan)", null, "Sterren bekijken", "Vliegtuigen bekijken", "Instellingen openen", "Starten met Windows", null, "Afsluiten"],
                TrayMenuTexts.MenuOrder);
        }

        [Fact]
        public void Rule22_WorkModeBalloon_KeepsItsTexts()
        {
            Assert.Equal("Werkmodus aan", TrayMenuTexts.WorkModeOnTitle);
            Assert.Equal("Alle schermen blijven aan.", TrayMenuTexts.WorkModeOnText);
            Assert.Equal("Werkmodus uit", TrayMenuTexts.WorkModeOffTitle);
            Assert.Equal("Inbrandbescherming is weer actief.", TrayMenuTexts.WorkModeOffText);
        }
    }
}
