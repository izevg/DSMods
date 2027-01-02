namespace DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

public delegate TResult PipelineNext<TContext, TResult>(TContext context);

public delegate TResult PipelineDecorator<TContext, TResult>(
    TContext context,
    PipelineNext<TContext, TResult> next
);
