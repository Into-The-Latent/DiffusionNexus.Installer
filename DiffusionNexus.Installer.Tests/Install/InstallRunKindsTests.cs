using DiffusionNexus.Installer.Core.Install;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.History;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Install;

public class InstallRunKindsTests
{
    [Theory]
    [InlineData(WizardMode.FreshInstall, false, InstallRunKind.Install)]
    [InlineData(WizardMode.ModelsOnly, false, InstallRunKind.ModelDownload)]
    [InlineData(WizardMode.UpdateExisting, true, InstallRunKind.Update)]
    [InlineData(WizardMode.UpdateExisting, false, InstallRunKind.Extend)]
    public void Every_path_of_the_wizard_has_its_kind_of_run(WizardMode mode, bool updateOnly, InstallRunKind expected)
    {
        var selection = new WizardSelection
        {
            Workload = new InstallationConfiguration { Name = "ComfyUI" }, Mode = mode, UpdateOnly = updateOnly,
        };

        InstallRunKinds.From(selection).Should().Be(expected);
    }
}
