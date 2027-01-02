using System;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Pipelines;

internal sealed class PipelineFrame<TResult>
{
    internal bool Active { get; set; }
    internal bool Entered { get; set; }
    internal bool Completed { get; set; }
    internal bool DoubleNext { get; set; }
    internal TResult NextResult { get; set; } = default!;
    internal Exception? TerminalError { get; set; }

    internal void Reset()
    {
        Active = false;
        Entered = false;
        Completed = false;
        DoubleNext = false;
        NextResult = default!;
        TerminalError = null;
    }
}
