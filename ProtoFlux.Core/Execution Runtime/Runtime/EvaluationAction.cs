using System.Runtime.CompilerServices;

namespace ProtoFlux.Runtimes.Execution
{
    internal readonly struct EvaluationAction<C>
        where C : ExecutionContext
    {
        public readonly IExecutionNode<C> node;
        public readonly ExecutionContext.StackLayout stackLayout;

        public EvaluationAction(IExecutionNode<C> node, short[] stackLayout, short valueSize, short objectSize)
        {
            this.node = node;
            this.stackLayout = new ExecutionContext.StackLayout(stackLayout, valueSize, objectSize);
        }

        public EvaluationAction(IExecutionNode<C> node)
        {
            this.node = node;
            this.stackLayout = default;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)] //TODO: test difference
        public void Run(C context)
        {
            context.stackLayout = stackLayout;
            node.Evaluate(context);
        }

        public override string ToString() => $"Eval: {node}. StackLayout: {stackLayout}";
    }
}
