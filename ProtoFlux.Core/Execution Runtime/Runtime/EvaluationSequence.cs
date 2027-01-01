using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using ProtoFlux.Core;

namespace ProtoFlux.Runtimes.Execution
{
    internal class EvaluationSequence<C>
        where C : ExecutionContext
    {
        public const long OPTIMIZATION_CHECK_INTERVAL = 10000;
        public const int MIN_ELEMENTS_FOR_COMPILATION = 4;

        public ExecutionRuntime<C> Runtime { get; }
        public long EvaluateCalls { get; private set; } = 0;
        public long CacheHits { get; private set; } = 0;

        bool isRoot;
        HashSet<IExecutionNode<C>> rootNodes = new HashSet<IExecutionNode<C>>();
        IExecutionNode<C> firstNode;
        List<IOutput> outputs;

        public int Index { get; private set; }
        public bool IsLocal { get; private set; }

        List<EvaluationAction<C>> evaluationSequence = new List<EvaluationAction<C>>();
        private Action<C> CompiledAction;

        public EvaluationSequence(ExecutionRuntime<C> runtime, List<IOutput> outputs)
        {
            this.Runtime = runtime;
            this.Index = -1;

            this.outputs = outputs;

            isRoot = true;

            // deduplicate the nodes - multiple outputs can actually come from the same node
            foreach (var output in outputs)
            {
                if (output.OwnerNode is IExecutionNode<C> ownerNode)
                {
                    rootNodes.Add(ownerNode);

                    if (firstNode == null)
                        firstNode = ownerNode;
                }
            }
        }

        public EvaluationSequence(ExecutionRuntime<C> runtime, IExecutionNode<C> node, int index)
        {
            this.Runtime = runtime;
            this.Index = index;

            rootNodes.Add(node);
            firstNode = node;

            // it'll always be local
            if (!node.CanBeEvaluated)
                MarkLocal();
        }

        internal void MarkLocal()
        {
            IsLocal = true;
        }

        internal void Analyze(EvaluationAnalysisContext<C> context)
        {
            foreach (var node in rootNodes)
            {
                if (isRoot)
                {
                    if (context.MarkNodeEvaluated(node, this, false))
                        continue;
                }

                AnalyzeRecursive(node, context);
            }
        }

        void AnalyzeRecursive(IExecutionNode<C> node, EvaluationAnalysisContext<C> context)
        {
            if (!node.CanBeEvaluated)
                return;

            for (int i = 0; i < node.InputCount; i++)
            {
                var source = node.GetInputSource(i);

                if (source == null || source.OwnerNode is DataImportNode)
                    continue;

                var sourceNode = (IExecutionNode<C>)source.OwnerNode;

                var isConditional = node.IsInputConditional(i);

                if (context.MarkNodeEvaluated(sourceNode, this, isConditional) || isConditional)
                    continue;

                AnalyzeRecursive(sourceNode, context);
            }
        }

        // Build the evaluation sequence
        internal void Build(EvaluationBuildContext<C> context)
        {
            // Recursively walk the nodes
            foreach (var node in rootNodes)
            {
                if (Runtime.IsLocalNode(node))
                    MarkLocal();

                if (!BuildRecursive(node, context) && isRoot)
                {
                    // must pop the values back onto the stack once it's done, since it'll be exported out
                    for (int i = 0; i < outputs.Count; i++)
                    {
                        var output = outputs[i];

                        if (output.OwnerNode != node)
                            continue;

                        switch (output.OutputDataClass)
                        {
                            case DataClass.Value:
                                evaluationSequence.Add(new EvaluationAction<C>(
                                    new LoadValueFromLocal<C>(ExecutionHelper.SizeOf(output.OutputType),
                                        Runtime.GetLocalValueMapping(output))));
                                break;

                            case DataClass.Object:
                                evaluationSequence.Add(new EvaluationAction<C>(
                                    new LoadObjectFromLocal<C>(1, Runtime.GetLocalValueMapping(output))
                                    ));
                                break;

                            default:
                                throw new NotImplementedException("Unsupported data class: " + output.OutputDataClass);
                        }
                    }
                }
            }
        }

        bool BuildRecursive(IExecutionNode<C> node, EvaluationBuildContext<C> context)
        {
            if (!node.CanBeEvaluated)
                return false;

            var stackLayout = node.GetDefaultStackLayout();
            short valueSize = 0;
            short objectSize = 0;
            bool stackLayoutModified = false;
            bool isLocalNode = false;

            var argumentCount = node.ArgumentCount;

            if (argumentCount > node.FixedInputCount)
            {
                // must create a custom stack layout
                var dynamicStackLayout = new short[argumentCount];
                stackLayoutModified = true;

                if (stackLayout != null)
                    Array.Copy(stackLayout, dynamicStackLayout, stackLayout.Length);

                var fixedCount = stackLayout?.Length ?? 0;

                int valueOffset = 0;
                int objectOffset = 0;

                for (int i = argumentCount - 1; i >= fixedCount; i--)
                {
                    switch (node.GetInputTypeClass(i))
                    {
                        case DataClass.Value:
                            valueOffset -= node.GetValueInputSize(i);
                            dynamicStackLayout[i] = (short)valueOffset;
                            break;

                        case DataClass.Object:
                            objectOffset -= 1;
                            dynamicStackLayout[i] = (short)objectOffset;
                            break;

                        default:
                            throw new NotSupportedException("Unsupported data class: " + node.GetInputTypeClass(i));
                    }
                }

                // must adjust the offset of the fixed parts
                for (int i = 0; i < fixedCount; i++)
                {
                    switch (node.GetInputTypeClass(i))
                    {
                        case DataClass.Value:
                            dynamicStackLayout[i] += (short)valueOffset;
                            break;

                        case DataClass.Object:
                            dynamicStackLayout[i] += (short)objectOffset;
                            break;

                        default:
                            throw new NotSupportedException("Unsupported data class: " + node.GetInputTypeClass(i));
                    }
                }

                stackLayout = dynamicStackLayout;
            }

            if (Runtime.IsLocalNode(node))
            {
                // check if it has its own sequence, in which case it'll reference this sequence to evaluate
                var sequence = Runtime.GetSequence(node);

                if (sequence != null)
                {
                    if (sequence == this)
                        isLocalNode = true;
                    else
                    {
                        evaluationSequence.Add(new EvaluationAction<C>(new EvaluateSequence<C>(sequence), null, 0, 0));
                        return false;
                    }
                }
                else
                {
                    // it's double-evaluation within the same sequence, check if it's already been evaluated
                    // in which case it'll simply be skipped, as the result is statically stored
                    if (context.MarkEvaluated(node))
                        return false;

                    // generate evaluation and make sure that after the value is stored appropriatelly
                    isLocalNode = true;
                }
            }

            for (int i = 0; i < node.InputCount; i++)
            {
                if (node.IsInputConditional(i))
                    continue;

                var source = node.GetInputSource(i);

                if (source != null)
                {
                    if (source.OwnerNode is DataImportNode || !BuildRecursive((IExecutionNode<C>)source.OwnerNode, context))
                    {
                        // modify the stack layout
                        if (!stackLayoutModified)
                        {
                            stackLayout = stackLayout.ToArray(); // copy the array DO NOT modify the original
                            stackLayoutModified = true;
                        }

                        int stackOffset;
                        var dataClass = node.GetInputTypeClass(i);

                        switch (dataClass)
                        {
                            case DataClass.Value:
                                stackOffset = node.GetValueInputSize(i);
                                break;

                            case DataClass.Object:
                                stackOffset = 1;
                                break;

                            default:
                                throw new NotImplementedException("Invalid data class type");
                        }

                        // Must offset all the values that come after, since this one won't be used
                        for (int n = i - 1; n >= 0; n--)
                            if (stackLayout[n] < 0 && node.GetInputTypeClass(n) == dataClass)
                                stackLayout[n] += (short)stackOffset;

                        stackLayout[i] = (short)Runtime.GetLocalValueMapping(source);
                    }
                    else
                    {
                        switch (node.GetInputTypeClass(i))
                        {
                            case DataClass.Value:
                                valueSize += (short)node.GetValueInputSize(i);
                                break;

                            case DataClass.Object:
                                objectSize++;
                                break;

                            default:
                                throw new NotImplementedException("Invalid data class type");
                        }
                    }
                }
                else
                {
                    // Inject a default value
                    var inputType = node.GetInputType(i);
                    Type nodeType;

                    switch (node.GetInputTypeClass(i))
                    {
                        case DataClass.Value:
                            nodeType = typeof(PushValue<,>).MakeGenericType(typeof(C), inputType);
                            valueSize += (short)node.GetValueInputSize(i);
                            break;

                        case DataClass.Object:
                            nodeType = typeof(PushObject<,>).MakeGenericType(typeof(C), inputType);
                            objectSize++;
                            break;

                        default:
                            throw new NotImplementedException("Unsupported data class");
                    }

                    var defaultValueNode = (IExecutionNode<C>)Activator.CreateInstance(nodeType, node.GetInputDefaultValue(i));

                    evaluationSequence.Add(new EvaluationAction<C>(defaultValueNode, null, 0, 0));
                }
            }

            evaluationSequence.Add(new EvaluationAction<C>(node, stackLayout, valueSize, objectSize));

            if (isLocalNode)
            {
                var mapping = Runtime.GetStaticNodeMapping(node);

                if (mapping.isImplicit)
                    evaluationSequence.Add(new EvaluationAction<C>(new PopToLocal<C>(mapping), null, 0, 0));
            }

            return !isLocalNode;
        }

        internal void CheckForOptimization()
        {
            bool changed = false;
            if (changed)
            {
                CompiledAction = null;
            }

            if (evaluationSequence.Count >= MIN_ELEMENTS_FOR_COMPILATION && CompiledAction == null)
            {
                ForceCompile();
            }
        }

        internal void ForceCompile()
        {
            var contextParameter = Expression.Parameter(typeof(C), "context");
            var actions = new List<Expression>();
            foreach (EvaluationAction<C> action in evaluationSequence)
            {
                actions.Add(Expression.Assign(Expression.PropertyOrField(contextParameter, nameof(ExecutionContext.stackLayout)), Expression.Constant(action.stackLayout)));
                actions.Add(Expression.Call(Expression.Constant(action.node), nameof(IExecutionNode<C>.Evaluate), null, contextParameter));
            }
            CompiledAction = Expression.Lambda<Action<C>>(Expression.Block(actions), contextParameter).Compile();
        }

        internal T EvaluateValue<T>(IOutput output, C context)
            where T : unmanaged
        {
            Evaluate(context);

            if (IsLocal && !isRoot)
                return context.Values.Read<T>(Runtime.GetLocalValueMapping(output));
            else
                return context.Values.Pop<T>();
        }

        internal T EvaluateObject<T>(IOutput output, C context)
        {
            Evaluate(context);

            if (IsLocal && !isRoot)
                return context.Objects.Read<T>(Runtime.GetLocalValueMapping(output));
            else
                return context.Objects.Pop<T>();
        }

        internal void EvaluateValueToStack<T>(IOutput output, C context)
            where T : unmanaged
        {
            Evaluate(context);

            if (IsLocal && !isRoot)
                context.Values.Push(context.Values.Read<T>(Runtime.GetLocalValueMapping(output)));
        }

        internal void EvaluateObjectToStack<T>(IOutput output, C context)
        {
            Evaluate(context);

            if (IsLocal && !isRoot)
                context.Objects.Push(context.Objects.Read<T>(Runtime.GetLocalValueMapping(output)));
        }

        internal void Evaluate(C context)
        {
            EvaluateCalls++;

            if (EvaluateCalls % OPTIMIZATION_CHECK_INTERVAL == 0)
            {
                CheckForOptimization();
            }
            if (IsLocal && !isRoot)
            {
                // already been evaluated, result is stored, so nothing more to do
                // TODO!!! Is this actually correct? There can be multiple nodes and some of them might be evaluated, while others not
                if (Runtime.IsEvaluated(firstNode, context))
                {
                    CacheHits++;
                    return;
                }

                Runtime.MarkEvaluated(firstNode, context);
            }
           
            if (CompiledAction != null)
            {
                CompiledAction(context);
                return;
            }

            // Evaluate all the nodes in the sequence
            foreach (var action in evaluationSequence)
            {
                action.Run(context);
            }
        }

        public string ToDebugString(string prefix = "")
        {
            var str = new StringBuilder();

            int index = 0;

            foreach (var action in evaluationSequence)
            {
                if (action.node is EvaluateSequence<C> nestedEval)
                {
                    str.AppendLine($"{prefix}[{index++}] - {nestedEval.Sequence.ToString()} (StackLayout: {action.stackLayout})");
                    str.Append(nestedEval.Sequence.ToDebugString(prefix + "---"));
                }
                else
                {
                    string nodeText;

                    if (action.node is PopToLocal<C> popToLocal)
                        nodeText = $"PopToLocal ({popToLocal.Mapping})";
                    else if (action.node is LoadValueFromLocal<C> loadValueFromLocal)
                        nodeText = $"LoadValueFromLocal (Offset: {loadValueFromLocal.Offset}, Size: {loadValueFromLocal.Size})";
                    else if (action.node is LoadObjectFromLocal<C> loadObjectFromLocal)
                        nodeText = $"LoadObjectFromLocal (Offset: {loadObjectFromLocal.Offset}, Size: {loadObjectFromLocal.Size})";
                    else if (action.node is EvaluateSequence<C> evalSequence)
                        nodeText = evalSequence.ToString();
                    else
                        nodeText = action.node.ToString();

                    str.AppendLine($"{prefix}[{index++}] - {nodeText} (StackLayout: {action.stackLayout})");
                }
            }

            return str.ToString();
        }

        public override string ToString() => $"{GetType().GetNiceTypeName()} (Index: {Index}) - Steps: {evaluationSequence.Count}, IsLocal: {IsLocal}, IsRoot: {isRoot}";
    }
}
