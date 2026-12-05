using Bunit;
using DiffusionNexus.Installer.Core.Host;
using DiffusionNexus.Installer.Core.Install;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.Electron.Components.Shared;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>
/// The guard that asks before the window closes on a running install, a download or an update
/// (#71). Electron ends the .NET process the moment the window goes, so without it a click on the
/// X stops the run with no cancel code at all and leaves a half-downloaded <c>.part</c> file behind.
///
/// bUnit runs none of close-guard.js, so these tests plan the module and check what the component
/// asks of it: arm while a run goes, disarm when it ends, and disarm before it closes the
/// installer -- a quit that runs while the guard is armed would be held back by the guard itself.
/// </summary>
public class CloseGuardTests : BunitContext
{
    private const string Module = "./js/close-guard.js";

    private readonly Mock<IInstallSession> _session = new();
    private readonly Mock<IPostInstallActions> _actions = new();
    private readonly List<string> _order = [];
    private InstallPhase _phase = InstallPhase.Idle;
    private BunitJSModuleInterop _module;

    public CloseGuardTests()
    {
        _session.SetupGet(s => s.Phase).Returns(() => _phase);
        _session.Setup(s => s.Cancel()).Callback(() => _order.Add("cancel"));
        _actions.SetupGet(a => a.CanCloseInstaller).Returns(true);
        _actions.Setup(a => a.CloseInstallerAsync())
            .Callback(() => _order.Add($"close after {JSInterop.Invocations["disarm"].Count} disarm"))
            .Returns(Task.CompletedTask);
        _actions.Setup(a => a.ShowInstallerAsync()).Returns(Task.CompletedTask);

        Services.AddSingleton(_session.Object);
        Services.AddSingleton(_actions.Object);

        _module = JSInterop.SetupModule(Module);
        _module.SetupVoid("arm", _ => true).SetVoidResult();
        _module.SetupVoid("disarm").SetVoidResult();
    }

    private async Task PlanAsync(WizardMode mode)
    {
        var workload = new InstallationConfiguration { Name = "Fooocus" };
        workload.Repository.Type = RepositoryType.Fooocus;

        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = workload, Mode = mode });

        _session.SetupGet(s => s.Plan).Returns(plan);
    }

    private void Phase(InstallPhase phase)
    {
        _phase = phase;
        _session.Raise(s => s.Changed += null);
    }

    private int Arms => JSInterop.Invocations["arm"].Count;

    private int Disarms => JSInterop.Invocations["disarm"].Count;

    /// <summary>A running models-only download with the guard rendered and armed.</summary>
    private async Task<IRenderedComponent<CloseGuard>> GuardOverARunAsync(WizardMode mode = WizardMode.ModelsOnly)
    {
        await PlanAsync(mode);
        _phase = InstallPhase.Running;

        var guard = Render<CloseGuard>();
        guard.WaitForAssertion(() => Arms.Should().Be(1));
        return guard;
    }

    private static Task AskToCloseAsync(IRenderedComponent<CloseGuard> guard) =>
        guard.InvokeAsync(() => guard.Instance.OnCloseRequested());

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<CloseGuard> guard, string text) =>
        guard.FindAll(".modal-actions button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public async Task It_arms_when_a_run_starts_and_disarms_when_it_ends()
    {
        await PlanAsync(WizardMode.FreshInstall);
        var guard = Render<CloseGuard>();
        guard.WaitForAssertion(() => JSInterop.Invocations["import"].Should().ContainSingle());

        Arms.Should().Be(0, "nothing is running, so a close goes through as it always did");

        Phase(InstallPhase.Running);
        guard.WaitForAssertion(() => Arms.Should().Be(1));

        Phase(InstallPhase.Completed);
        guard.WaitForAssertion(() => Disarms.Should().Be(1));
        Arms.Should().Be(1);
    }

    [Fact]
    public async Task It_arms_at_once_over_a_run_that_is_already_going()
    {
        // The session outlives the page, and a circuit reconnect rebuilds the layout mid-run.
        await GuardOverARunAsync();
    }

    [Fact]
    public async Task It_never_arms_outside_electron()
    {
        // A browser would put up its own "Leave site?" box, and has no installer to close anyway.
        _actions.SetupGet(a => a.CanCloseInstaller).Returns(false);
        await PlanAsync(WizardMode.ModelsOnly);
        _phase = InstallPhase.Running;

        var guard = Render<CloseGuard>();
        Phase(InstallPhase.Running);

        JSInterop.Invocations.Should().BeEmpty("outside Electron the module is not even loaded");
        guard.FindAll(".modal-card").Should().BeEmpty();
    }

    [Theory]
    [InlineData(WizardMode.FreshInstall, "An installation is running", "Cancel installation", "Keep installing")]
    [InlineData(WizardMode.ModelsOnly, "A download is running", "Cancel download", "Keep downloading")]
    [InlineData(WizardMode.UpdateExisting, "An update is running", "Cancel update", "Keep updating")]
    public async Task A_close_during_a_run_asks_first_in_the_words_of_its_cancel_button(
        WizardMode mode, string title, string cancelButton, string keep)
    {
        var guard = await GuardOverARunAsync(mode);
        guard.FindAll(".modal-card").Should().BeEmpty();

        await AskToCloseAsync(guard);

        guard.Find(".modal-backdrop .modal-card[role=dialog] h2").TextContent.Should().Be(title);
        guard.Find(".modal-card p").TextContent.Should().Be(
            $"If you close now, it stops, the same as {cancelButton}. A file that is still downloading is removed.");

        var buttons = guard.FindAll(".modal-actions button");
        buttons.Select(b => b.TextContent.Trim()).Should().Equal(keep, "Stop and close");
        buttons[0].ClassList.Should().Contain("btn-secondary");
        buttons[1].ClassList.Should().Contain("btn-primary");
    }

    [Fact]
    public async Task Keep_closes_the_dialog_and_leaves_the_run_alone()
    {
        var guard = await GuardOverARunAsync();
        await AskToCloseAsync(guard);

        Button(guard, "Keep downloading").Click();

        guard.FindAll(".modal-card").Should().BeEmpty();
        _session.Verify(s => s.Cancel(), Times.Never);
        _actions.Verify(a => a.CloseInstallerAsync(), Times.Never);
        Disarms.Should().Be(0, "the run goes on, so the next close has to ask again");
    }

    [Fact]
    public async Task Stop_cancels_waits_for_the_run_to_end_disarms_and_only_then_closes()
    {
        var guard = await GuardOverARunAsync();
        guard.Instance.StopTimeout = TimeSpan.FromHours(1);
        await AskToCloseAsync(guard);

        Button(guard, "Stop and close").Click();

        _order.Should().Equal("cancel");
        guard.Find(".modal-card p").TextContent.Should().Be("Stopping…");
        guard.FindAll(".modal-actions button").Should().OnlyContain(b => b.HasAttribute("disabled"));
        _actions.Verify(a => a.CloseInstallerAsync(), Times.Never, "the run has not ended yet");

        Phase(InstallPhase.Cancelled);

        guard.WaitForAssertion(() => _order.Should().Equal("cancel", "close after 1 disarm"));
    }

    [Fact]
    public async Task Stop_closes_after_the_time_limit_when_the_run_does_not_end()
    {
        // The window can always be closed: a run stuck in a step that ignores the token must not
        // hold it for ever.
        var guard = await GuardOverARunAsync();
        guard.Instance.StopTimeout = TimeSpan.Zero;
        await AskToCloseAsync(guard);

        Button(guard, "Stop and close").Click();

        guard.WaitForAssertion(() => _order.Should().Equal("cancel", "close after 1 disarm"));

        // Still Running, and a change arrives: arming again now would hold back the quit. The
        // empty InvokeAsync lets the change's posted work run first, so the count is not read early.
        Phase(InstallPhase.Running);
        await guard.InvokeAsync(() => { });
        Arms.Should().Be(1);
    }

    [Fact]
    public async Task A_run_that_ends_while_the_dialog_is_open_takes_the_dialog_away_and_keeps_the_window()
    {
        // The result is what the user wants to read now; closing on them would hide it.
        var guard = await GuardOverARunAsync();
        await AskToCloseAsync(guard);

        Phase(InstallPhase.Completed);

        guard.WaitForAssertion(() => guard.FindAll(".modal-card").Should().BeEmpty());
        _actions.Verify(a => a.CloseInstallerAsync(), Times.Never);
        _session.Verify(s => s.Cancel(), Times.Never);
        Disarms.Should().Be(1);
    }

    [Fact]
    public async Task A_second_close_while_the_dialog_is_open_changes_nothing()
    {
        var guard = await GuardOverARunAsync();
        guard.Instance.StopTimeout = TimeSpan.FromHours(1);
        await AskToCloseAsync(guard);

        await AskToCloseAsync(guard);
        guard.FindAll(".modal-card").Should().ContainSingle();

        Button(guard, "Stop and close").Click();
        await AskToCloseAsync(guard);

        guard.FindAll(".modal-card").Should().ContainSingle();
        guard.Find(".modal-card p").TextContent.Should().Be("Stopping…");
        _session.Verify(s => s.Cancel(), Times.Once);
        _actions.Verify(a => a.CloseInstallerAsync(), Times.Never);
    }

    [Fact]
    public async Task A_close_that_arrives_after_the_run_ended_goes_through()
    {
        // The run ended between the close and the disarm reaching the page: nothing to ask about.
        var guard = await GuardOverARunAsync();
        _phase = InstallPhase.Completed;

        await AskToCloseAsync(guard);

        guard.FindAll(".modal-card").Should().BeEmpty();
        guard.WaitForAssertion(() => _order.Should().Equal("close after 1 disarm"));
    }

    [Fact]
    public async Task A_page_that_is_gone_never_breaks_the_session_event()
    {
        // Changed is raised from the install's own thread; an interop failure escaping into it
        // would surface in the pipeline, not on the screen.
        await PlanAsync(WizardMode.ModelsOnly);
        _module.SetupVoid("arm", _ => true).SetException(new JSDisconnectedException("The circuit is gone."));
        _module.SetupVoid("disarm").SetException(new JSDisconnectedException("The circuit is gone."));
        var guard = Render<CloseGuard>();
        guard.WaitForAssertion(() => JSInterop.Invocations["import"].Should().ContainSingle());

        var raise = () =>
        {
            Phase(InstallPhase.Running);
            Phase(InstallPhase.Completed);
        };

        raise.Should().NotThrow();
        guard.WaitForAssertion(() => Disarms.Should().Be(1));
        await guard.InvokeAsync(() => DisposeComponentsAsync());
    }

    [Fact]
    public async Task Opening_the_dialog_brings_the_window_forward()
    {
        // A close asked for from the taskbar of a minimized window would open the dialog where
        // nobody sees it, and the next stop is Task Manager -- the unclean kill this is here to stop.
        var guard = await GuardOverARunAsync();

        await AskToCloseAsync(guard);
        await AskToCloseAsync(guard);

        guard.FindAll(".modal-card").Should().ContainSingle();
        _actions.Verify(a => a.ShowInstallerAsync(), Times.Once);
    }

    [Fact]
    public async Task A_window_that_cannot_be_brought_forward_still_gets_the_dialog()
    {
        _actions.Setup(a => a.ShowInstallerAsync()).ThrowsAsync(new InvalidOperationException("No window."));
        var guard = await GuardOverARunAsync();

        await AskToCloseAsync(guard);

        guard.FindAll(".modal-card").Should().ContainSingle();
    }

    [Fact]
    public async Task The_answer_to_the_page_never_waits_for_the_window_to_come_forward()
    {
        // close-guard.js gives the answer 5 s and takes the guard off when it runs out. Bringing the
        // window forward is a round trip to Electron with no limit of its own: waited for, a slow one
        // would leave the dialog on screen over a guard the page has already dropped.
        _actions.Setup(a => a.ShowInstallerAsync()).Returns(new TaskCompletionSource().Task);
        var guard = await GuardOverARunAsync();

        var answered = AskToCloseAsync(guard);

        await answered.WaitAsync(TimeSpan.FromSeconds(5));
        guard.FindAll(".modal-card").Should().ContainSingle();
        _actions.Verify(a => a.ShowInstallerAsync(), Times.Once);
    }

    [Fact]
    public async Task Keep_puts_the_guard_back_on_in_case_the_page_took_it_off()
    {
        // The page drops its guard by itself when an answer comes too late. The user who presses
        // Keep wants the next close asked about as well.
        var guard = await GuardOverARunAsync();
        await AskToCloseAsync(guard);

        Button(guard, "Keep downloading").Click();

        guard.WaitForAssertion(() => Arms.Should().Be(2));
        Disarms.Should().Be(0);
    }

    [Fact]
    public async Task A_quit_that_failed_leaves_the_guard_on_for_the_next_run()
    {
        _actions.Setup(a => a.CloseInstallerAsync()).ThrowsAsync(new InvalidOperationException("Quit refused."));
        var guard = await GuardOverARunAsync();
        guard.Instance.StopTimeout = TimeSpan.FromHours(1);
        await AskToCloseAsync(guard);

        Button(guard, "Stop and close").Click();
        Phase(InstallPhase.Cancelled);
        guard.WaitForAssertion(() => _actions.Verify(a => a.CloseInstallerAsync(), Times.Once));
        guard.WaitForAssertion(() => guard.FindAll(".modal-card").Should().BeEmpty());

        Phase(InstallPhase.Running);

        guard.WaitForAssertion(() => Arms.Should().Be(2, "a new run is guarded like the first"));
    }
}
