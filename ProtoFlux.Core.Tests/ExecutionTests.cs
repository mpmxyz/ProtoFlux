using ProtoFlux.Runtimes.Execution;
using ProtoFlux.Runtimes.Execution.Nodes;
using ExecutionContext = ProtoFlux.Runtimes.Execution.ExecutionContext;
using ProtoFlux.Core.TestNodes;
using System.Diagnostics;

namespace ProtoFlux.Core.Tests
{
    [TestClass]
    public class ExecutionTests
    {
        [TestMethod]
        public void ImpulseFlow()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var step0 = runtime.AddNode<TestImpulseNode>();
            var step1 = runtime.AddNode<TestImpulseNode>();
            var step2 = runtime.AddNode<TestImpulseNode>();

            step0.OnTriggered += () => sequence.Add(0);
            step1.OnTriggered += () => sequence.Add(1);
            step2.OnTriggered += () => sequence.Add(2);

            step0.Next.Target = step1;
            step1.Next.Target = step2;

            runtime.AddImpulseImport(step0);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);
            runtime.ExecuteImpulseImport(0, context);
            runtime.EndStackFrame(context);

            Assert.AreEqual(3, sequence.Count);
            Assert.AreEqual(0, sequence[0]);
            Assert.AreEqual(1, sequence[1]);
            Assert.AreEqual(2, sequence[2]);
        }

        [TestMethod]
        public void BrokenImpulseFlow()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var step0 = runtime.AddNode<TestImpulseNode>();
            var step1 = runtime.AddNode<TestImpulseNode>();
            var step2 = runtime.AddNode<TestImpulseNode>();

            step0.OnTriggered += () => sequence.Add(0);
            step1.OnTriggered += () => sequence.Add(1);
            step2.OnTriggered += () => sequence.Add(2);

            step0.Next.Target = step1;
            step1.Next.Target = step2;

            step1.Continue = false;

            runtime.AddImpulseImport(step0);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);
            runtime.ExecuteImpulseImport(0, context);
            runtime.EndStackFrame(context);

            Assert.AreEqual(2, sequence.Count);
            Assert.AreEqual(0, sequence[0]);
            Assert.AreEqual(1, sequence[1]);
        }

        [TestMethod]
        public void ConditionalFlow()
        {
            var sequence = new List<bool>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var startStep = runtime.AddNode<TestImpulseNode>();
            var testIf = runtime.AddNode<If>();
            var stepTrue = runtime.AddNode<TestImpulseNode>();
            var stepFalse = runtime.AddNode<TestImpulseNode>();
            var value = runtime.AddNode<ValueConstant<bool>>();

            stepFalse.OnTriggered += () => sequence.Add(false);
            stepTrue.OnTriggered += () => sequence.Add(true);

            startStep.Next.Target = testIf;

            testIf.OnTrue.Target = stepTrue;
            testIf.OnFalse.Target = stepFalse;
            testIf.Condition.Source = value;

            runtime.AddImpulseImport(startStep);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);

            runtime.ExecuteImpulseImport(0, context);

            value.Value = true;
            runtime.ExecuteImpulseImport(0, context);

            value.Value = false;
            runtime.ExecuteImpulseImport(0, context);

            runtime.EndStackFrame(context);

            Assert.AreEqual(3, sequence.Count);
            Assert.AreEqual(false, sequence[0]);
            Assert.AreEqual(true, sequence[1]);
            Assert.AreEqual(false, sequence[2]);
        }

        [TestMethod]
        public void ForLoop_Parasitic()
        {
            int[] unusedCounts = [0, 1, 2, 3];
            foreach (int unusedAddCount in unusedCounts)
            {
                var sequence = new List<int>();

                var group = new NodeGroup("Group");
                var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

                var startStep = runtime.AddNode<TestImpulseNode>();
                var testFor = runtime.AddNode<For>();
                var iterations = runtime.AddNode<ValueConstant<int>>();
                var value = runtime.AddNode<ValueConstant<int>>();
                var accumulator = runtime.AddNode<LocalValue<int>>();
                var usedAdd = runtime.AddNode<TestAddNodeInt>();
                var writeNode = runtime.AddNode<ValueWrite<int>>();

                startStep.Next.Target = testFor;

                iterations.Value = 1000000;

                testFor.Count.Source = iterations;
                testFor.LoopIteration.Target = writeNode;

                writeNode.Variable.Target = accumulator;
                writeNode.Value.Source = usedAdd;

                value.Value = 123123;
                usedAdd.A.Source = value;

                for (int i = 0; i < unusedAddCount; i++)
                {
                    var unusedAdd1 = runtime.AddNode<TestAddNodeInt>();
                    var unusedAdd2 = runtime.AddNode<TestAddNodeInt>();
                    var unusedWrite = runtime.AddNode<ValueWrite<int>>();
                    unusedAdd1.A.Source = usedAdd;
                    unusedAdd2.A.Source = unusedAdd1;
                    unusedWrite.Value.Source = unusedAdd2;
                }

                runtime.AddImpulseImport(startStep);

                runtime.Rebuild();

                for (int step = 0; step < 2; step++){
                    var context = new ExecutionContext();
                    
                    runtime.BeginStackFrame(context);

                    var stopwatch = Stopwatch.StartNew();

                    runtime.ExecuteImpulseImport(0, context);

                    var duration = stopwatch.Elapsed.TotalMilliseconds;
                    Console.WriteLine($"{unusedAddCount} -> {duration} ms");

                    runtime.EndStackFrame(context);
                }
            }
        }

        [TestMethod]
        public void MultiActionNode()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var startStep = runtime.AddNode<TestImpulseNode>();
            var testIf = runtime.AddNode<If>();
            var condition = runtime.AddNode<ValueConstant<bool>>();
            var dualAction = runtime.AddNode<TestDualActionNode>();

            dualAction.OnFirst += () => sequence.Add(1);
            dualAction.OnSecond += () => sequence.Add(2);

            startStep.Next.Target = testIf;

            testIf.OnTrue.Target = dualAction.First;
            testIf.OnFalse.Target = dualAction.Second;
            testIf.Condition.Source = condition;

            runtime.AddImpulseImport(startStep);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);

            runtime.ExecuteImpulseImport(0, context);

            condition.Value = true;
            runtime.ExecuteImpulseImport(0, context);

            condition.Value = false;
            runtime.ExecuteImpulseImport(0, context);

            Assert.AreEqual(3, sequence.Count);
            Assert.AreEqual(2, sequence[0]);
            Assert.AreEqual(1, sequence[1]);
            Assert.AreEqual(2, sequence[2]);
        }

        [TestMethod]
        public void ImpulseList()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var startStep = runtime.AddNode<TestImpulseNode>();
            var multiplexer = runtime.AddNode<ImpulseMultiplexer>();
            var test0 = runtime.AddNode<TestImpulseNode>();
            var test1 = runtime.AddNode<TestImpulseNode>();
            var test2 = runtime.AddNode<TestImpulseNode>();
            var input = runtime.AddNode<ValueConstant<int>>();

            startStep.OnTriggered += () => sequence.Add(-1);
            test0.OnTriggered += () => sequence.Add(0);
            test1.OnTriggered += () => sequence.Add(1);
            test2.OnTriggered += () => sequence.Add(2);

            startStep.Next.Target = multiplexer;

            multiplexer.Impulses.AddImpulse(test0);
            multiplexer.Impulses.AddImpulse(test1);
            multiplexer.Impulses.AddImpulse(test2);
            multiplexer.Index.Source = input;

            runtime.AddImpulseImport(startStep);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);

            runtime.ExecuteImpulseImport(0, context);

            input.Value = 1;
            runtime.ExecuteImpulseImport(0, context);

            input.Value = 2;
            runtime.ExecuteImpulseImport(0, context);

            runtime.EndStackFrame(context);

            Assert.AreEqual(6, sequence.Count);
            Assert.AreEqual(-1, sequence[0]);
            Assert.AreEqual(0, sequence[1]);
            Assert.AreEqual(-1, sequence[2]);
            Assert.AreEqual(1, sequence[3]);
            Assert.AreEqual(-1, sequence[4]);
            Assert.AreEqual(2, sequence[5]);
        }

        [TestMethod]
        public void ActionList()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var startStep = runtime.AddNode<TestImpulseNode>();
            var multiplex = runtime.AddNode<ImpulseMultiplexer>();
            var testFirst = runtime.AddNode<TestImpulseNode>();
            var input = runtime.AddNode<ValueConstant<int>>();
            var demultiplex = runtime.AddNode<ImpulseDemultiplexer>();
            var eval = runtime.AddNode<TestEvaluateValueOnImpulseNode<int>>();

            eval.OnTriggered += value => sequence.Add(value);

            startStep.Next.Target = multiplex;

            multiplex.Impulses.AddImpulse(testFirst);
            multiplex.Impulses.AddImpulse(demultiplex.Operations.AddOperation());
            multiplex.Impulses.AddImpulse(demultiplex.Operations.AddOperation());
            multiplex.Impulses.AddImpulse(demultiplex.Operations.AddOperation());
            multiplex.Impulses.AddImpulse(demultiplex.Operations.AddOperation());
            multiplex.Index.Source = input;

            testFirst.OnTriggered += ()=> sequence.Add(-1);

            demultiplex.OnTriggered.Target = eval;
            eval.Value.Source = demultiplex.Index;

            runtime.AddImpulseImport(startStep);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);

            runtime.ExecuteImpulseImport(0, context);

            input.Value = 1;
            runtime.ExecuteImpulseImport(0, context);

            input.Value = 2;
            runtime.ExecuteImpulseImport(0, context);

            input.Value = 3;
            runtime.ExecuteImpulseImport(0, context);

            input.Value = 4;
            runtime.ExecuteImpulseImport(0, context);

            runtime.EndStackFrame(context);

            Assert.AreEqual(5, sequence.Count, "Sequence.Count");
            Assert.AreEqual(-1, sequence[0], "Value 0");
            Assert.AreEqual(0, sequence[1], "Value 1");
            Assert.AreEqual(1, sequence[2], "Value 2");
            Assert.AreEqual(2, sequence[3], "Value 3");
            Assert.AreEqual(3, sequence[4], "Value 4");
        }

        [TestMethod]
        public void ImpulseExport()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var startStep = runtime.AddNode<TestImpulseNode>();
            var ifNode = runtime.AddNode<If>();
            var comparison = runtime.AddNode<TestComparisonNode>();
            var nested = runtime.AddNode<NestedNode<ExecutionContext>>();
            var nestedOut = runtime.AddNode<TestImpulseNode>();

            var export = runtime.AddCallExport();
            runtime.AddImpulseImport(startStep);
            var valueImport = runtime.AddValueImport<float>();

            comparison.A.Source = valueImport;

            nested.Target = runtime;
            nested.MapTarget();

            startStep.Next.Target = ifNode;
            ifNode.OnTrue.Target = nested.Operations.GetOperation(0);
            ifNode.OnFalse.Target = export;
            ifNode.Condition.Source = comparison;

            nested.Impulses.GetImpulse(0).Target = nestedOut;

            nestedOut.OnTriggered += () => sequence.Add(0);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);
            runtime.SetValueImport(valueImport, 1f, context);
            runtime.ExecuteSequence(startStep, context);
            runtime.EndStackFrame(context);

            Assert.AreEqual(1, sequence.Count);
            Assert.AreEqual(0, sequence[0]);
        }

        [TestMethod]
        public void ImpulseExportWithValueExport()
        {
            var sequence = new List<int>();

            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var startStep = runtime.AddNode<TestImpulseNode>();
            var forNode = runtime.AddNode<For>();
            var nested = runtime.AddNode<NestedNode<ExecutionContext>>();
            var nestedOut = runtime.AddNode<TestEvaluateValueOnImpulseNode<int>>();
            var ifNode = runtime.AddNode<If>();

            var export = runtime.AddCallExport();
            runtime.AddImpulseImport(startStep);
            var iterations = runtime.AddNode<ValueConstant<int>>();
            var condition = runtime.AddValueImport<bool>();
            runtime.AddExport(forNode.Iteration);

            iterations.Value = 4;

            forNode.Count.Source = iterations;

            nested.Target = runtime;
            nested.MapTarget();

            startStep.Next.Target = forNode;
            forNode.LoopIteration.Target = ifNode;

            ifNode.OnTrue.Target = nested.Operations.GetOperation(0);
            ifNode.OnFalse.Target = export;
            ifNode.Condition.Source = condition;

            nested.Impulses.GetImpulse(0).Target = nestedOut;
            nestedOut.Value.Source = nested.Outputs.GetValueOutput<int>(0);

            nestedOut.OnTriggered += value => sequence.Add(value);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);
            runtime.SetValueImport(condition, true, context);
            runtime.ExecuteSequence(startStep, context);
            runtime.EndStackFrame(context);

            Assert.AreEqual(4 * 4, sequence.Count);

            for(int i = 0; i < 4*4; i++)
                Assert.AreEqual(i % 4, sequence[i]);
        }

        [TestMethod]
        public void SimpleExecutionOperation()
        {
            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var store = runtime.AddNode<StoredValue<int>>();
            var write = runtime.AddNode<ValueWrite<int>>();
            var operationNode = runtime.AddNode<TestExecutionOperationNode>();

            write.Variable.Target = store;
            write.Value.Source = operationNode.Value;
            operationNode.Pulse.Target = write;

            runtime.AddExport(store);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);
            runtime.DoOnEachNode<ITestExecutionOperation>((node, context) => node.Run(context, 42), context, true);
            runtime.RunEvaluation(context);
            runtime.EndStackFrame(context);

            Assert.AreEqual(42, context.Values.Pop<int>());
        }

        [TestMethod]
        public void StackOverflow()
        {
            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var store = runtime.AddNode<StoredValue<int>>();
            var write = runtime.AddNode<ValueWrite<int>>();
            var operationNode = runtime.AddNode<TestExecutionOperationNode>();

            write.Variable.Target = store;
            write.Value.Source = operationNode.Value;
            operationNode.Pulse.Target = write;

            runtime.AddExport(store);

            runtime.Rebuild();

            var context = new ExecutionContext();

            // Let's loop a number of times. If everything is perfectly matched, this will work properly, but if not
            // the stack will end up overflowing due to accumulation of data
            for (int i = 0; i < 1000000; i++)
            {
                runtime.BeginStackFrame(context);
                runtime.DoOnEachNode<ITestExecutionOperation>((node, context) => node.Run(context, i), context, true);
                runtime.EndStackFrame(context);
            }
        }

        [TestMethod]
        public void NestedExecutionOperation()
        {
            var rootGroup = new NodeGroup("RootGroup");
            var nestedGroup = new NodeGroup("NestedGroup");

            var rootRuntime = rootGroup.AddRuntime<ExecutionRuntime<ExecutionContext>>();
            var nestedRuntime = nestedGroup.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var operationNode = nestedRuntime.AddNode<TestExecutionOperationNode>();
            var add = nestedRuntime.AddNode<TestAddNodeInt>();

            var impulseExport = nestedRuntime.AddCallExport();
            var valueImport = nestedRuntime.AddValueImport<int>();
            nestedRuntime.AddExport(add);

            add.A.Source = valueImport;
            add.B.Source = operationNode.Value;

            operationNode.Pulse.Target = impulseExport;

            var write = rootRuntime.AddNode<ValueWrite<int>>();
            var local = rootRuntime.AddNode<LocalValue<int>>();
            var constant = rootRuntime.AddNode<ValueConstant<int>>();
            var nested = rootRuntime.AddNestedNode(nestedRuntime);

            constant.Value = 10;

            write.Variable.Target = local;
            write.Value.Source = nested.Outputs.GetValueOutput<int>(0);

            nested.Impulses.SetImpulseTarget(0, write);
            nested.Inputs.SetInputSource(0, constant);

            rootRuntime.AddExport(local);

            rootRuntime.Rebuild();
            nestedRuntime.Rebuild();

            var context = new ExecutionContext();

            rootRuntime.BeginStackFrame(context);
            rootRuntime.DoOnEachNode<ITestExecutionOperation>((node, context) => node.Run(context, 42), context, true);
            rootRuntime.RunEvaluation(context);
            rootRuntime.EndStackFrame(context);

            Assert.AreEqual(42 + 10, context.Values.Pop<int>());

            rootRuntime.BeginStackFrame(context);
            rootRuntime.DoOnEachNode<ITestExecutionOperation>((node, context) => node.Run(context, -2), context, true);
            rootRuntime.RunEvaluation(context);
            rootRuntime.EndStackFrame(context);

            Assert.AreEqual(-2 + 10, context.Values.Pop<int>());
        }

        // This test is Earthmark's fault! :3
        [TestMethod]
        public void ContinuationListWithSingleElement()
        {
            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var random = runtime.AddNode<TestContinuationList>();
            var step = runtime.AddNode<TestImpulseNode>();

            bool triggered = false;

            step.OnTriggered = () => triggered = true;

            runtime.AddImpulseImport(random);

            random.Impulses.AddImpulse(step);

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);

            runtime.ExecuteImpulseImport(0, context);

            runtime.EndStackFrame(context);

            Assert.IsTrue(triggered);
        }

        [TestMethod]
        public void ValidationAndBuildStressTest()
        {
            var group = new NodeGroup("Test");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            for (int n = 0; n < 1000; n++)
            {
                ContinuationRelay relay = null;

                for (int i = 0; i < 1000; i++)
                {
                    var newRelay = runtime.AddNode<ContinuationRelay>();

                    if (relay == null)
                        runtime.AddImpulseImport(newRelay);
                    else
                        relay.Next.Target = newRelay;

                    relay = newRelay;
                }

                var export = runtime.AddContinuationExport();
                relay.Next.Target = export;
            }

            for (int i = 0; i < 2; i++)
            {
                var s = System.Diagnostics.Stopwatch.StartNew();
                var result = runtime.ValidateImpulseConnections();
                s.Stop();
                Console.WriteLine("Validation: " + s.Elapsed);

                s.Restart();
                runtime.Rebuild();
                s.Stop();
                Console.WriteLine("Build: " + s.Elapsed);

                Console.WriteLine();
            }
        }

        [TestMethod]
        public void TestStackOverflow()
        {
            var group = new NodeGroup("Test");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var @for = runtime.AddNode<For>();
            var count = runtime.AddValueConstant(1000);

            runtime.AddImpulseImport(@for);

            @for.LoopIteration.Target = @for;
            @for.Count.Source = count;

            // This is technically valid, since it's not an infinite continuation
            Assert.AreEqual(null, group.ValidateImpulseConnections());

            runtime.Rebuild();

            var context = new ExecutionContext();

            Exception ex = null;

            try
            {
                runtime.BeginStackFrame(context);
                runtime.ExecuteImpulseImport(0, context);
                runtime.EndStackFrame(context);
            }
            catch(StackOverflowException stackOverflow)
            {
                ex = stackOverflow;
            }

            Assert.IsInstanceOfType(ex, typeof(StackOverflowException));
        }

        [TestMethod]
        public void ForExecutionAbort()
        {
            var group = new NodeGroup("Test");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var @for = runtime.AddNode<For>();
            var callRelay = runtime.AddNode<CallRelay>();
            var count = runtime.AddValueConstant(1000);

            runtime.AddImpulseImport(@for);

            @for.LoopEnd.Target = callRelay;
            @for.Count.Source = count;

            callRelay.OnTriggered.Target = @for;

            Assert.AreEqual(null, group.ValidateImpulseConnections());

            runtime.Rebuild();

            var context = new ExecutionContext();

            Exception ex = null;

            try
            {
                Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));

                    context.AbortExecution = true;
                });

                runtime.BeginStackFrame(context);
                runtime.ExecuteImpulseImport(0, context);
                runtime.EndStackFrame(context);
            }
            catch(ExecutionAbortedException abortException)
            {
                ex = abortException;
            }

            Assert.IsInstanceOfType(ex, typeof(ExecutionAbortedException));
        }

        [TestMethod]
        public async Task AsyncWhileExecutionAbort()
        {
            var group = new NodeGroup("Test");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var @while = runtime.AddNode<AsyncWhile>();
            var @true = runtime.AddValueConstant(true);

            @while.Condition.Source = @true;

            runtime.AddImpulseImport(@while, true);

            Assert.AreEqual(null, group.ValidateImpulseConnections());

            runtime.Rebuild();

            var context = new ExecutionContext();

            Exception ex = null;

            try
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));

                    context.AbortExecution = true;
                });

                runtime.BeginStackFrame(context);
                await runtime.ExecuteAsyncImpulseImport(0, context);
                runtime.EndStackFrame(context);
            }
            catch (ExecutionAbortedException abortException)
            {
                ex = abortException;
            }

            Assert.IsInstanceOfType(ex, typeof(ExecutionAbortedException));
        }

        [TestMethod]
        public async Task AsyncChainWithRelay()
        {
            var group = new NodeGroup("Test");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var delay0 = runtime.AddNode<DelaySecondsFloat>();
            var delay1 = runtime.AddNode<DelaySecondsFloat>();
            var relay = runtime.AddNode<ContinuationRelay>();
            var final = runtime.AddNode<TestImpulseNode>();

            var delayValue = runtime.AddValueConstant(1f);

            runtime.AddAsyncImpulseImport(delay0);

            delay0.Duration.Source = delayValue;
            delay1.Duration.Source = delayValue;

            delay0.Next.Target = relay;
            relay.Next.Target = delay1;
            delay1.Next.Target = final;

            bool triggered = false;

            final.OnTriggered = () => triggered = true;

            Assert.IsNull(runtime.ValidateImpulseConnections());

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);
            await runtime.ExecuteAsyncImpulseImport(0, context);
            runtime.EndStackFrame(context);

            Assert.IsTrue(triggered);
        }

        // ImpulseMultiplexer would cause an error while building the node graph if it's used immediately before an async operation in an async flow.
        // See https://github.com/Yellow-Dog-Man/Resonite-Issues/issues/2352
        [TestMethod]
        public async Task ImpulseDemultiplexerInAsyncFlow()
        {
            var group = new NodeGroup("Group");
            var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

            var asyncCall = runtime.AddNode<ExternalAsyncCall<ExecutionContext>>();
            var impulseDemultiplexer = runtime.AddNode<ImpulseDemultiplexer>();
            var delay = runtime.AddNode<DelaySecondsFloat>();
            var final = runtime.AddNode<TestImpulseNode>();

            bool triggered = false;

            asyncCall.Target.Target = impulseDemultiplexer.Operations.AddOperation();
            
            impulseDemultiplexer.OnTriggered.Target = delay;
            
            delay.Next.Target = final;

            final.OnTriggered = () => { triggered = true; };

            Assert.IsNull(runtime.ValidateImpulseConnections());

            runtime.Rebuild();

            var context = new ExecutionContext();

            runtime.BeginStackFrame(context);

            await asyncCall.Execute(context);

            runtime.EndStackFrame(context);

            Assert.IsTrue(triggered);
        }
    }
}
