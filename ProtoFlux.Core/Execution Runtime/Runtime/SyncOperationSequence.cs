using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using ProtoFlux.Core;

namespace ProtoFlux.Runtimes.Execution
{
    internal class SyncOperationSequence<C> : OperationSequence<C, ISyncOperation, ExecutionOperationHandler<C>>
        where C : ExecutionContext
    {
        public SyncOperationSequence(ExecutionRuntime<C> runtime, ISyncOperation origin) : base(runtime, origin)
        {
        }

        public override bool IsAsync => false;
        Func<C, IOperation>? compiled = null;

        protected override ExecutionOperationHandler<C> GetHandler(IOperation operation)
        {
            IExecutionNode node;

            switch(operation)
            {
                case ProtoFlux.Core.Operation nodeOperation:
                    node = (IExecutionNode)nodeOperation.OwnerNode;

                    if (node.IsOperationPassthrough(nodeOperation.Index))
                        return null;

                    return node.GetOperationHandler<C>(nodeOperation.Index);

                case SyncOperationList.Operation listOperation:
                    return ((IExecutionNode)listOperation.OwnerNode).GetDynamicOperationHandler<C>(listOperation.List.Index, listOperation.Index);

                case MixedOperationList.Operation mixedListOperation:
                    if (mixedListOperation.IsAsync)
                        throw new InvalidOperationException("Target list operation is async, cannot get handler for SyncOperationSequence");

                    return ((IExecutionNode)mixedListOperation.OwnerNode).GetDynamicOperationHandler<C>(mixedListOperation.List.Index, mixedListOperation.Index);

                case IExecutionOperationNode selfOperationNode:
                    return selfOperationNode.GetHandler<C>();

                case CallExport callExport:
                    var callWrapper = new CallExportWrapper<C>(callExport.Index);
                    return callWrapper.Execute;

                case ContinuationExport continuationExport:
                    var continationWrapper = new ContinuationExportWrapper<C>(continuationExport.Index);
                    return continationWrapper.Execute;

                default:
                    throw new ArgumentException("Could not extract handler from: " + operation);
            }
        }

        public override void Build()
        {
            base.Build();
            return;
            //TODO: async compile
            var context = Expression.Parameter(typeof(C), "context");
            var runtime = Expression.Constant(Runtime);
            var undirty = Expression.IfThen(
                test: Expression.Call(runtime, typeof(ExecutionRuntime<C>).GetMethod(nameof(ExecutionRuntime<C>.IsEvaluationDirty)), context),
                ifTrue: Expression.Call(runtime, typeof(ExecutionRuntime<C>).GetMethod(nameof(ExecutionRuntime<C>.ClearEvaluatedFlags), BindingFlags.NonPublic | BindingFlags.Instance), context));
            var nullReference = Expression.Constant(null, typeof(IOperation));

            Expression? next = null;
            foreach (var operation in operationSequence.AsEnumerable().Reverse())
            {
                var operationResult = Expression.Block(
                    undirty,
                    Expression.Call(Expression.Constant(operation), typeof(ExecutionOperationHandler<C>).GetMethod(nameof(ExecutionOperationHandler<C>.Invoke)), context)
                );
                if (next == null)
                {
                    next = operationResult;
                }
                else
                {
                    next = Expression.Condition(
                        test: Expression.NotEqual(operationResult, nullReference),
                        ifTrue: next,
                        ifFalse: nullReference
                    );
                }
            }

            next ??= nullReference;

            compiled = Expression.Lambda<Func<C, IOperation>>(next, context).Compile();
        }

        public override IOperation ExecuteSync(C context)
        {
            if (compiled != null)
            {
                return compiled(context);
            }
            IOperation next = null;

            foreach (var operation in operationSequence)
            {
                if (Runtime.IsEvaluationDirty(context))
                    Runtime.ClearEvaluatedFlags(context);

                next = operation(context);

                if (next == null)
                    return null;
            }

            return next;
        }
    }
}
