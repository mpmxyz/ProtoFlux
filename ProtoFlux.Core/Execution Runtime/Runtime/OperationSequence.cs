using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProtoFlux.Core;

namespace ProtoFlux.Runtimes.Execution
{
    internal interface IOperationSequence<C>
        where C : ExecutionContext
    {
        ExecutionRuntime<C> Runtime { get; }
        bool IsAsync { get; }
        int SequenceSteps { get; }
        void Build();

        IOperation ExecuteSync(C context);
        Task<IOperation> ExecuteAsync(C context);

    }

    internal abstract class OperationSequence<C, O, H> : IOperationSequence<C>
        where C : ExecutionContext
        where O : class, IOperation
        where H : Delegate
    {
        public ExecutionRuntime<C> Runtime { get; }
        public int SequenceSteps => operationSequence.Count;

        readonly O origin;
        protected List<H> operationSequence { get; private set; } = new List<H>();

        public abstract bool IsAsync { get; }

        public OperationSequence(ExecutionRuntime<C> runtime, O origin)
        {
            this.Runtime = runtime;
            this.origin = origin;
        }

        void IOperationSequence<C>.Build()
        {
            IOperation operation = origin;
            IOperation initialOperationSkip = null;

            while (operation != null)
                operation = BuildOperationStep(operation, ref initialOperationSkip);

            // Check if the last one is impulse export and mark it as last appropriatelly
            // This allows impulse exports to be handled more efficiently as continuations, instead of recursive calls
            if (operationSequence.Count == 0)
                return;

            var lastEntry = operationSequence[operationSequence.Count - 1];

            if (lastEntry.Target is ImpulseExportWrapper<C> impulseExport)
                impulseExport.IsLast = true;
        }

        internal void StitchSequence(Node node, IOperation initialOperationSkip)
        {
            // it's passthrough operation, but we're switching sequences
            // first check if this node only has a single call (or no calls)
            // that need to be stiched
            IOperation target = null;

            for (int i = 0; i < node.ImpulseCount; i++)
            {
                var impulseTarget = node.GetImpulseTarget(i);

                if (impulseTarget != null)
                {
                    if (target == null)
                        target = impulseTarget;
                    else
                        throw new InvalidProgramException("Cannot have passthrough operations on nodes that have multiple impulse outputs");
                }
            }

            if (target != null)
            {
                // stitch the operation
                Runtime.MapSequence(initialOperationSkip, target);
            }
            else
                Runtime.SetNullSequence(initialOperationSkip);
        }

        internal IOperation BuildOperationStep(IOperation operation, ref IOperation initialOperationSkip)
        {
            var handler = GetHandler(operation);

            // Passthrough operations will not have a handle
            if (handler != null)
            {
                operationSequence.Add(handler);
                initialOperationSkip = null;
            }
            else if (initialOperationSkip == null)
                initialOperationSkip = operation;

            var node = operation.OwnerNode;

            // it's likely an impulse export
            if (node == null || operation is ImpulseExport)
                return null;

            var operationIndex = operation.FindLinearOperationIndex();

            // If it has more continuations, they will be executed dynamically, we can stop
            if (!node.OperationHasSingleContinuation(operationIndex))
            {
                if (handler == null)
                    StitchSequence(node, initialOperationSkip);

                return null;
            }

            for (int i = 0; i < node.FixedImpulseCount; i++)
            {
                // Only continuations can be sequenced
                if (node.GetImpulseType(i) != ImpulseType.Continuation)
                    continue;

                if (!node.CanOperationContinueTo(operationIndex, node.GetImpulseName(i)))
                    continue;

                // automatically sequence any continuations
                var target = node.GetImpulseTarget(i);

                if (target != null && IsSupported(target))
                    return target;
            }

            // We need to run through dynamic impulse lists can have the one continuation
            for (int i = 0; i < node.DynamicImpulseCount; i++)
            {
                if (!node.CanOperationContinueTo(operationIndex, node.GetImpulseListName(i)))
                    continue;

                var list = node.GetImpulseList(i);

                for (int n = 0; n < list.Count; n++)
                {
                    if (list.GetImpulseType(n) != ImpulseType.Continuation)
                        continue;

                    var target = list.GetImpulseTarget(n);

                    if (target != null && IsSupported(target))
                        return target;
                }
            }

            // We reached the end of the sequence, but we're skipping over some nodes
            // We need to stitch the sequence as well by aliasing
            if (handler == null)
                StitchSequence(node, initialOperationSkip);

            return null;
        }

        protected virtual bool IsSupported(IOperation operation) => operation is O || operation is ContinuationExport;

        protected abstract H GetHandler(IOperation operation);

        public virtual IOperation ExecuteSync(C context) => throw new InvalidOperationException("Sync execution is not supported on this sequence");
        public virtual Task<IOperation> ExecuteAsync(C context) => throw new InvalidOperationException("Async execution is not supported on this sequence");
    }
}
