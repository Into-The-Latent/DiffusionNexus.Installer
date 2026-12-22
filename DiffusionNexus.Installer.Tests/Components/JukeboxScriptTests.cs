using System.Text.RegularExpressions;
using DiffusionNexus.Installer.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>
/// wwwroot/js/jukebox.js. Nothing compiles this app's JavaScript and no bUnit test can execute it
/// -- the component tests plan the module away -- so the one bug jukebox.js has already had went
/// unnoticed by the whole suite. This is the compiler it lacks, in the same spirit as
/// <see cref="StylesheetTests"/>. See <see cref="InstallLogScriptTests"/> for the other script.
/// </summary>
public class JukeboxScriptTests
{
    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DiffusionNexus.Installer.slnx")))
            dir = dir.Parent;
        var root = dir?.FullName ?? throw new InvalidOperationException("Repo root not found above the test output folder.");
        return File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));
    }

    private static string Script() => Read("DiffusionNexus.Installer.Electron", "wwwroot", "js", "jukebox.js");

    private static string Stylesheet() => Read("DiffusionNexus.Installer.Electron", "wwwroot", "app.css");

    [Fact]
    public void The_opening_scroll_is_instant_and_not_auto()
    {
        // `auto` reads like "no animation" and is the opposite: per CSSOM-View it means "use the
        // element's computed scroll-behavior", and .jukebox-track sets `scroll-behavior: smooth`.
        // The first version of this line shipped `auto` and therefore animated -- the strip slid
        // visibly from the last tile back to the first on every entry to the screen, and the
        // ResizeObserver's first callback read the position being left rather than the one being
        // reached, so both arrows showed the wrong state for the length of the animation.
        var script = Script();

        var opening = Regex.Match(script, @"scrollTo\(\{\s*left:\s*0,\s*behavior:\s*'(?<how>\w+)'");
        opening.Success.Should().BeTrue("the observer opens the strip at its first tile");
        opening.Groups["how"].Value.Should().Be("instant");

        // The half that makes `auto` wrong. If this ever goes, the rule above can be revisited --
        // but they have to be read together, which is why they are asserted together.
        var track = Regex.Match(Stylesheet(), @"\.jukebox-track\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
        track.Should().Contain("scroll-behavior: smooth");
    }

    [Fact]
    public void Paging_stays_smooth()
    {
        // The other call is the one that SHOULD animate: it is a journey, not a starting position.
        Script().Should().Contain("behavior: 'smooth'");
    }

    [Fact]
    public void Edge_reports_are_sent_only_when_they_change()
    {
        // A smooth scroll fires `scroll` dozens of times and the counts change only when a tile
        // crosses an edge. Without the guard every frame is a round trip over the SignalR circuit.
        var script = Script();

        script.Should().Contain("last.hiddenBefore === next.hiddenBefore && last.hiddenAfter === next.hiddenAfter");
        script.Should().Contain("invokeMethodAsync('OnEdgesChanged'");
    }

    [Fact]
    public void The_script_sends_the_names_the_page_reads()
    {
        // Blazor binds the report to JukeboxEdges by property name. A name that drifts binds to zero:
        // both arrows stay dim for ever, and every page test still passes, because they build the
        // record themselves.
        var script = Script();
        foreach (var property in typeof(JukeboxEdges).GetProperties())
        {
            var name = char.ToLowerInvariant(property.Name[0]) + property.Name[1..];
            script.Should().MatchRegex($@"return\s*\{{[^}}]*\b{name}\b[^}}]*\}}", $"the report must carry {name}");
        }
    }

    [Fact]
    public void What_is_hidden_is_counted_from_the_tiles_themselves()
    {
        // Scroll position says whether there is more, not how much. The tiles' own rectangles
        // against the track's do, and they are right at any window width and any tile width.
        var script = Script();
        script.Should().Contain("track.children").And.Contain("getBoundingClientRect()");
        script.Should().NotContain("atStart").And.NotContain("atEnd", "the counts replaced the two flags");
    }

    [Fact]
    public void A_tile_counts_on_the_side_where_the_edge_cuts_it()
    {
        // Nothing runs this script in a test, so the rule itself is pinned as text, like the change
        // guard above. Swap the two counters and the wrong arrow lights with the wrong number; drop
        // the pixel of tolerance and a tile that ends on the edge by a fraction counts as cut off,
        // which leaves an arrow lit at the far end. Every other test stays green in both cases.
        var script = Script();
        script.Should().Contain("if (rect.left < box.left - 1) hiddenBefore++;");
        script.Should().Contain("else if (rect.right > box.right + 1) hiddenAfter++;");
    }

    [Fact]
    public void Observing_hands_back_something_that_can_be_detached()
    {
        // The scroll listener and the ResizeObserver hold a reference back to the .NET component.
        // Welcome.razor calls dispose() on this handle; if the handle stops carrying one, the
        // leak is silent.
        Script().Should().Contain("dispose()").And.Contain("removeEventListener('scroll'").And.Contain("resize.disconnect()");
    }

    [Fact]
    public void A_changed_tile_count_is_reported()
    {
        // Welcome rebuilds the strip when a catalog apply lands while it is shown (#36). The
        // track's own box is set by the grid, so more or fewer tiles change its scrollWidth
        // without resizing it: the ResizeObserver stays silent and an arrow stays disabled in
        // front of a tile it could reach. Watching the track's children reports it.
        var script = Script();
        script.Should().MatchRegex(@"new MutationObserver\(report\)");
        script.Should().MatchRegex(@"\.observe\(track,\s*\{\s*childList:\s*true\s*\}\)");
        script.Should().Contain("tiles.disconnect()");
    }
}
