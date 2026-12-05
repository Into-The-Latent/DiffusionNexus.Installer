using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>
/// wwwroot/js/close-guard.js, guarded the way <see cref="InstallLogScriptTests"/> guards its
/// script: nothing compiles it and bUnit runs none of it, so <see cref="CloseGuardTests"/> can only
/// prove what the component asks of it. Each assertion here is a way the window could end up held
/// open that no other test would see -- and the window must always be closable (#71).
/// </summary>
public class CloseGuardScriptTests
{
    private static string Script()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DiffusionNexus.Installer.slnx")))
            dir = dir.Parent;
        var root = dir?.FullName ?? throw new InvalidOperationException("Repo root not found above the test output folder.");
        return File.ReadAllText(Path.Combine(root, "DiffusionNexus.Installer.Electron", "wwwroot", "js", "close-guard.js"));
    }

    private static string Handler() =>
        Regex.Match(Script(), @"function onBeforeUnload\(event\) \{(?<body>.*?)\n\}", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void It_holds_a_close_only_while_armed_connected_and_not_reloading()
    {
        // The first line of the handler decides; everything after it holds the close back.
        Handler().TrimStart().Should().StartWith("if (!owner || !connected || reloading || errorShown()) return;");
    }

    [Fact]
    public void It_holds_the_close_the_way_electron_honours()
    {
        Handler().Should().Contain("event.preventDefault();").And.Contain("event.returnValue = false;");
    }

    [Fact]
    public void A_reload_is_never_held()
    {
        // A reload during a run rejoins the session and loses nothing; held, it would become a
        // close. The Navigation API tells the two apart, and without it the page behaves as before.
        Script().Should().Contain("window.navigation?.addEventListener('navigate'")
            .And.Contain("if (event.navigationType === 'reload') reloading = true;");
    }

    [Fact]
    public void The_error_bar_counts_as_not_connected()
    {
        // Its "Reload" link is the way out of a dead circuit.
        var errorShown = Regex.Match(Script(), @"function errorShown\(\) \{(?<body>[^}]*)\}").Groups["body"].Value;

        errorShown.Should().Contain("display !== 'none'");
        Script().Should().Contain("getElementById('blazor-error-ui')");
    }

    [Fact]
    public void An_error_bar_that_was_dismissed_still_counts()
    {
        // Its dismiss button hides the bar, but the circuit stays dead: held then, the close would
        // be handed to an app that cannot answer, and the first click on the X would do nothing.
        Script().Should().MatchRegex(@"new MutationObserver\(errorShown\)\s*\.observe\(errorBar,");
        var errorShown = Regex.Match(Script(), @"function errorShown\(\) \{(?<body>[^}]*)\}").Groups["body"].Value;
        errorShown.Should().Contain("errored = true").And.Contain("return errored;");
    }

    [Fact]
    public void A_call_that_fails_or_goes_unanswered_only_takes_the_guard_off()
    {
        // Not window.close(): the close that was held might have been a reload, and closing the
        // window ends the run. The next close goes through.
        var handler = Handler();

        handler.Should().Contain("Promise.race([asked.invokeMethodAsync('OnCloseRequested'), unanswered])",
            "a call that never answers must count as failed");
        handler.Should().MatchRegex(@"\.catch\(\(\) => \{[^}]*disarm\(\);",
            "a failed call takes the guard off");
        Script().Should().NotContain("window.close(");
    }

    [Fact]
    public void A_lost_connection_lets_the_window_close_and_the_page_reload()
    {
        // The reconnect dialog reloads the page when the server dropped the circuit; held back, the
        // user would have neither the old page nor a new one.
        Script().Should().Contain("addEventListener('components-reconnect-state-changed'")
            .And.Contain("connected = event.detail?.state === 'hide';");
    }

    [Fact]
    public void An_arm_counts_as_connected()
    {
        // The reconnect dialog closes itself after a resumed circuit, with no "hide" event. The
        // module outlives that, and a stale "not connected" would hold no close for the rest of the
        // page's life. An arm call comes over a live circuit, so it proves the connection is back.
        var arm = Regex.Match(Script(), @"export function arm\(dotNetRef\) \{(?<body>[^}]*)\}").Groups["body"].Value;

        arm.Should().Contain("connected = true;");
    }

    [Fact]
    public void Disarm_takes_the_handler_off()
    {
        var disarm = Regex.Match(Script(), @"export function disarm\(\) \{(?<body>[^}]*)\}").Groups["body"].Value;

        disarm.Should().Contain("owner = null;").And.Contain("removeEventListener('beforeunload', onBeforeUnload)");
    }
}
