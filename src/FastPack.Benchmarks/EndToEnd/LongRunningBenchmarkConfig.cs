using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using FastPack.Lib.Logging;

namespace FastPack.Benchmarks.EndToEnd;

/// <summary>
/// End-to-end runs (and the slow filter baseline) take seconds each, so only a few iterations with one invocation are measured.
/// </summary>
public class LongRunningBenchmarkConfig : ManualConfig
{
	public LongRunningBenchmarkConfig() : this(7)
	{
	}

	protected LongRunningBenchmarkConfig(int iterationCount)
	{
		AddJob(Job.Default
			.WithStrategy(RunStrategy.Monitoring)
			.WithLaunchCount(1)
			.WithWarmupCount(1)
			.WithIterationCount(iterationCount)
			.WithInvocationCount(1)
			.WithUnrollFactor(1));
	}
}

/// <summary>
/// For benchmarks whose baseline takes minutes per operation (diff extraction and filtering with many patterns).
/// </summary>
public class VeryLongRunningBenchmarkConfig : LongRunningBenchmarkConfig
{
	public VeryLongRunningBenchmarkConfig() : base(3)
	{
	}
}

internal static class BenchmarkLogger
{
	public static ILogger Create() => new TextWriterLogger(TextWriter.Null) { Quiet = true };
}