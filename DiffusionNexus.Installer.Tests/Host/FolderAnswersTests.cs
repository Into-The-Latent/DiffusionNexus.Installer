using DiffusionNexus.Installer.Core.Host;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Host;

public class FolderAnswersTests
{
    // A computer that is still starting: the first question runs into Windows' timeout while a later
    // one, asked when it was up, has long said yes.
    [Fact]
    public async Task An_older_question_does_not_replace_a_newer_answer()
    {
        using var gate = new ManualResetEventSlim();
        var answers = new FolderAnswers();

        var older = answers.AskAsync([@"\\nas\ai"], _ => { gate.Wait(TimeSpan.FromSeconds(30)); return false; });
        await answers.AskAsync([@"\\nas\ai"], _ => true);
        gate.Set();
        await older;

        answers.Exists(@"\\nas\ai").Should().BeTrue();
    }

    [Fact]
    public async Task A_newer_question_replaces_an_older_answer()
    {
        var answers = new FolderAnswers();
        answers.Exists(@"C:\ComfyUI").Should().BeNull();

        await answers.AskAsync([@"C:\ComfyUI"], _ => true);
        await answers.AskAsync([@"C:\ComfyUI"], _ => false);

        answers.Exists(@"c:\comfyui").Should().BeFalse("Windows does not tell the two apart");
    }
}
