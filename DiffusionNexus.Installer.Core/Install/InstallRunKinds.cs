using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.SDK.Models.History;

namespace DiffusionNexus.Installer.Core.Install;

/// <summary>What the install history calls the wizard's paths (#51).</summary>
public static class InstallRunKinds
{
    public static InstallRunKind From(WizardSelection selection) => selection.Mode switch
    {
        WizardMode.ModelsOnly => InstallRunKind.ModelDownload,
        WizardMode.UpdateExisting => selection.UpdateOnly ? InstallRunKind.Update : InstallRunKind.Extend,
        _ => InstallRunKind.Install,
    };
}
