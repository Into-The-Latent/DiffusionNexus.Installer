using System.Collections.Concurrent;

namespace DiffusionNexus.Installer.Core.Host;

/// <summary>
/// Which folders are there, asked off the caller's thread: an unreachable network path takes Windows
/// about 21 seconds to answer (#60), and a screen that asks while it renders is frozen for as long.
/// </summary>
public sealed class FolderAnswers
{
    /// <summary>
    /// How long <see cref="AskBrieflyAsync"/> waits. An ordinary folder answers well inside it, so a
    /// screen has the answer on its first render and nothing on it changes a moment later.
    /// </summary>
    private static readonly TimeSpan AnswerWait = TimeSpan.FromMilliseconds(200);

    private readonly ConcurrentDictionary<string, (int Question, bool Exists)> _answers = new(StringComparer.OrdinalIgnoreCase);
    private int _questions;

    /// <summary>Whether the folder was there when last asked; null while it has not answered.</summary>
    public bool? Exists(string folder) => _answers.TryGetValue(folder, out var answer) ? answer.Exists : null;

    /// <summary>
    /// Asks every folder again, one thread per drive or share, so one that does not answer holds up
    /// only its own. An earlier answer stands until the new one is there, and an answer that took
    /// longer than that of a later question is dropped: the later one knows more.
    /// </summary>
    /// <param name="exists">How a folder is asked.</param>
    /// <param name="answered">Raised off the caller's thread each time a drive or share is through.</param>
    public Task AskAsync(IEnumerable<string> folders, Func<string, bool> exists, Action? answered = null)
    {
        var question = Interlocked.Increment(ref _questions);
        return Task.WhenAll(folders.Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(Root, StringComparer.OrdinalIgnoreCase)
            .Select(group => Task.Factory.StartNew(
                () =>
                {
                    foreach (var folder in group)
                    {
                        var answer = (question, exists(folder));
                        _answers.AddOrUpdate(folder, answer, (_, known) => known.Question > question ? known : answer);
                    }
                    answered?.Invoke();
                },
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
    }

    /// <summary>As <see cref="AskAsync"/>, but waits only briefly: what takes longer is announced when it comes.</summary>
    /// <param name="late">Raised off the caller's thread, only for answers that came after this returned.</param>
    public async Task AskBrieflyAsync(IEnumerable<string> folders, Func<string, bool> exists, Action late)
    {
        var returned = false;
        var asked = AskAsync(folders, exists, () => { if (Volatile.Read(ref returned)) late(); });
        await Task.WhenAny(asked, Task.Delay(AnswerWait)).ConfigureAwait(false);
        Volatile.Write(ref returned, true);
    }

    private static string Root(string folder) => Path.GetPathRoot(folder) ?? string.Empty;
}
