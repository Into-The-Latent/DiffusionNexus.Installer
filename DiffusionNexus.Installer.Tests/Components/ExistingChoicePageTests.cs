using Bunit;
using DiffusionNexus.Installer.Electron.Components.Pages;
using DiffusionNexus.Installer.Electron.Services;
using DiffusionNexus.Installer.SDK.Shared.Services.Feedback;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Components;

public class ExistingChoicePageTests : BunitContext
{
    public ExistingChoicePageTests()
    {
        Services.AddSingleton(Mock.Of<IFeedbackReportingService>());
        Services.AddSingleton(OfflineCommunityLinks.Cache());
        Services.AddSingleton(OfflineServerMessages.Cache());
        UpdateSignals.Register(Services);
    }

    [Fact]
    public void Asks_what_the_user_wants_to_do()
    {
        var cut = Render<ExistingChoice>();

        cut.Find("h1").TextContent.Should().Be("What do you want to do?");
        cut.Find(".workload-screen-head p").TextContent.Should().Be("Choose one. Nothing changes until you confirm at the end.");
        cut.Find(".workload-screen-back").GetAttribute("href").Should().Be("/");
    }

    [Fact]
    public void Choice_models_card_links_on()
    {
        var cut = Render<ExistingChoice>();

        var card = cut.Find("a[data-role=models-card]");

        card.GetAttribute("href").Should().Be("/existing/models");
        card.TextContent.Should().Contain("Download models only")
            .And.Contain("Downloads a workload's models into any folder you choose. We don't check the folder, and nothing else is installed or changed.");
    }

    [Theory]
    [InlineData("update-card", SoftwareLogos.UpdateExisting)]
    [InlineData("models-card", SoftwareLogos.ModelsOnly)]
    public void Each_card_shows_its_picture_above_its_title(string role, string picture)
    {
        var cut = Render<ExistingChoice>();

        var card = cut.Find($"a[data-role={role}]");

        // #77. Decorative: the title right under it says the same, so a screen reader skips it.
        var art = card.QuerySelector(".choice-card-art img");
        art.Should().NotBeNull();
        art!.GetAttribute("src").Should().Be(picture);
        art.GetAttribute("alt").Should().BeEmpty();
        card.Children[0].ClassList.Should().Contain("choice-card-art").And.Contain("card-art", "the crop and border come from the shared rule");
    }

    [Fact]
    public void Choice_update_card_opens_the_update_path()
    {
        var cut = Render<ExistingChoice>();

        var card = cut.Find("[data-role=update-card]");

        card.TagName.Should().Be("A");
        card.GetAttribute("href").Should().Be("/existing/update");
        card.TextContent.Should().Contain("Update existing ComfyUI").And.NotContain("Coming soon");
    }
}
