using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Web.ShopNetwork;

/// <summary>
/// Print jobs on their way from the main PC, which prepares them, to the extra PC that asked, which has the printer. The extra PC keeps a
/// question open ("anything to print?"); a job answers it, and the result comes back in a call of its own. Nothing is kept: a job that is not
/// taken in time is dropped and reported as not printed, so a receipt can never come out later by surprise.
/// </summary>
public sealed class PcPrintJobs
{
    /// <summary>Longer than a printer may take to swallow a job (see Win32PrinterTransport), so the PC's own answer wins.</summary>
    private static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<int, Channel<Waiting>> _queues = new();
    private readonly ConcurrentDictionary<string, Waiting> _taken = new();

    private sealed class Waiting(int pc, PrintJob job)
    {
        public int Pc => pc;
        public PrintJob Job => job;
        public TaskCompletionSource<PrintJobResult> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool GivenUp { get; set; }
    }

    private Channel<Waiting> QueueOf(int pc) => _queues.GetOrAdd(pc, _ => Channel.CreateUnbounded<Waiting>());

    /// <summary>Hands a job to the PC and waits for its result. Null when it did not answer.</summary>
    public PrintJobResult? Run(int pc, PrintJobKind kind, string printer = "", string name = "", byte[]? bytes = null, string? text = null, bool quickFail = false)
    {
        var waiting = new Waiting(pc, new PrintJob(Guid.NewGuid().ToString("N"), kind, printer, name, bytes, text, quickFail));
        _taken[waiting.Job.Id] = waiting;
        QueueOf(pc).Writer.TryWrite(waiting);
        try
        {
            return waiting.Answer.Task.Wait(AnswerWait) ? waiting.Answer.Task.Result : null;
        }
        finally
        {
            waiting.GivenUp = true;
            _taken.TryRemove(waiting.Job.Id, out _);
        }
    }

    /// <summary>The next job for this PC, or null when there is none within <paramref name="wait"/>.</summary>
    public async Task<PrintJob?> NextAsync(int pc, TimeSpan wait, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait);
        try
        {
            while (true)
            {
                var next = await QueueOf(pc).Reader.ReadAsync(limit.Token);
                if (!next.GivenUp) return next.Job;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Done(int pc, PrintJobResult result)
    {
        if (_taken.TryGetValue(result.Id, out var waiting) && waiting.Pc == pc) waiting.Answer.TrySetResult(result);
    }
}
