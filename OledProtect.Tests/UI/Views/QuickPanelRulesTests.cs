using OledProtect.UI.Views;

namespace OledProtect.Tests.UI.Views
{
    /// <summary>The quick panel's choices (docs/GEDRAG.md rule 1 for the Oogrust row).</summary>
    public class QuickPanelRulesTests
    {
        // Bescherming, Werkmodus, Oogrust, then the actions.
        private static (bool IsActive, bool IsToggle)[] Rows(bool workMode, bool eyeComfort) =>
            [(!workMode, false), (workMode, false), (eyeComfort, true), (false, false), (false, false)];

        [Fact]
        public void Rule01_TheOogrustRowIsAModeRow_SoTheLineComesAfterIt()
        {
            Assert.Equal(3, QuickPanelRules.ModeCount(hasEyeComfort: true));
            Assert.Equal(2, QuickPanelRules.ModeCount(hasEyeComfort: false));
        }

        [Fact]
        public void Rule01_TheHighlightStartsOnTheCurrentMode_NotOnOogrust()
        {
            Assert.Equal(0, QuickPanelRules.StartIndex(Rows(workMode: false, eyeComfort: true)));
            Assert.Equal(1, QuickPanelRules.StartIndex(Rows(workMode: true, eyeComfort: true)));
            Assert.Equal(0, QuickPanelRules.StartIndex([]));
        }

        [Fact]
        public void Rule01_LettingGoOnOogrust_FlipsIt_AlsoWhileItIsOn()
        {
            Assert.True(QuickPanelRules.ChooseOnRelease(index: 2, indexAtPress: 0, isActive: true, isToggle: true));
            Assert.True(QuickPanelRules.ChooseOnRelease(index: 2, indexAtPress: 0, isActive: false, isToggle: true));
        }

        [Fact]
        public void LettingGo_WithoutMoving_OrOnTheModeThatIsOn_ChoosesNothing()
        {
            Assert.False(QuickPanelRules.ChooseOnRelease(index: 0, indexAtPress: 0, isActive: false, isToggle: false));
            Assert.False(QuickPanelRules.ChooseOnRelease(index: 1, indexAtPress: 0, isActive: true, isToggle: false));
            Assert.True(QuickPanelRules.ChooseOnRelease(index: 1, indexAtPress: 0, isActive: false, isToggle: false));
        }

        [Fact]
        public void Rule01_ClickingOogrustWhileOn_FlipsIt_ButClickingTheModeThatIsOn_JustCloses()
        {
            Assert.False(QuickPanelRules.ChoosingJustCloses(isActive: true, isToggle: true));
            Assert.True(QuickPanelRules.ChoosingJustCloses(isActive: true, isToggle: false));
            Assert.False(QuickPanelRules.ChoosingJustCloses(isActive: false, isToggle: false));
        }
    }
}
