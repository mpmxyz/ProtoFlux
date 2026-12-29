using ProtoFlux.Core.TestNodes;
using ProtoFlux.Runtimes.Execution;
using ProtoFlux.Runtimes.Execution.Nodes;
using System.Diagnostics;
using ExecutionContext = ProtoFlux.Runtimes.Execution.ExecutionContext;

namespace ProtoFlux.Core.Tests
{
    [TestClass]
    public class PerformanceTests
    {
        [TestMethod]
        public void ForLoop()
        {
            int[] writeCounts = [1, 10, 100];
            foreach (int writeCount in writeCounts)
            {
                var group = new NodeGroup("Group");
                var runtime = group.AddRuntime<ExecutionRuntime<ExecutionContext>>();

                var startStep = runtime.AddNode<TestImpulseNode>();
                var testFor = runtime.AddNode<For>();
                var iterations = runtime.AddNode<ValueConstant<int>>();
                var setValue = runtime.AddNode<ValueWrite<int>>();
                var nextValue = runtime.AddNode<TestAddNodeInt>();
                var counter = runtime.AddNode<LocalValue<int>>();

                startStep.Next.Target = testFor;

                testFor.Count.Source = iterations;

                testFor.LoopIteration.Target = setValue;

                setValue.Variable.Target = counter;
                setValue.Value.Source = nextValue;

                nextValue.A.Source = counter;
                nextValue.B.Source = testFor.Iteration;

                runtime.AddImpulseImport(startStep);

                runtime.Rebuild();


                int[] iterationExamples = [0, 5, 10, 100, 1000, 10000];
                ExecutionContext? context = null;
                void prepare()
                {
                    context = new ExecutionContext();
                }
                void run(int nRepetitions)
                {
                    for (int i = 0; i < nRepetitions; i++)
                    {
                        runtime.BeginStackFrame(context);
                        runtime.ExecuteImpulseImport(0, context);
                        runtime.EndStackFrame(context);
                    }
                }

                iterations.Value = 1000;

                int repetitions = 10000;
                prepare();
                run(repetitions);

                foreach (var count in iterationExamples)
                {
                    iterations.Value = count;
                    prepare();
                    var start = Stopwatch.GetTimestamp();
                    run(repetitions);
                    var stop = Stopwatch.GetTimestamp();
                    Console.WriteLine($"{count} -> {Stopwatch.GetElapsedTime(start, stop).TotalMicroseconds / repetitions} µs");
                }
            }
        }
    }
}
