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
    public void It_holds_a_close_only_while_armed_and_connected()
    {
        // The first line of the handler decides; everything after it holds the close back.
        Handler().TrimStart().Should().StartWith("if (!owner || !connected) return;");
    }

    [Fact]
    public void It_holds_the_close_the_way_electron_honours()
    {
        Handler().Should().Contain("event.preventDefault();").And.Contain("event.returnValue = false;");
    }

    [Fact]
    public void A_call_that_fails_or_goes_unanswered_lets_the_window_close()
    {
        var handler = Handler();

        handler.Should().Contain("Promise.race([asked.invokeMethodAsync('OnCloseRequested'), unanswered])",
            "a call that never answers must count as failed");
        handler.Should().MatchRegex(@"\.catch\(\(\) => \{[^}]*disarm\(\);\s*window\.close\(\);",
            "a failed call takes the guard off and closes the window itself");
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
    public void Disarm_takes_the_handler_off()
    {
        var disarm = Regex.Match(Script(), @"export function disarm\(\) \{(?<body>[^}]*)\}").Groups["body"].Value;

        disarm.Should().Contain("owner = null;").And.Contain("removeEventListener('beforeunload', onBeforeUnload)");
    }
}
