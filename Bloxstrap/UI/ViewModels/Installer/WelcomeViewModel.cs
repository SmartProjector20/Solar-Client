namespace Bloxstrap.UI.ViewModels.Installer
{
    public class WelcomeViewModel : NotifyPropertyChangedViewModel
    {
        // formatting is done here instead of in xaml, it's just a bit easier
        public string MainText => String.Format(
            Strings.Installer_Welcome_MainText,
            "[github.com/SmartProjector20/Solar-Client](https://github.com/SmartProjector20/Solar-Client)",
            "[its releases page](https://github.com/SmartProjector20/Solar-Client/releases)"
        );

        public bool CanContinue { get; set; } = false;
    }
}
