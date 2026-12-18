using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

namespace FastPack.Benchmarks;

class Program
{
	/// <summary>
	/// Select benchmarks with BenchmarkDotNet arguments, e.g.
	/// <c>dotnet run -c Release -- --filter *UnpackBenchmarks*</c> or <c>--filter *</c> for all of them.
	/// Without arguments an interactive selection is shown.
	/// </summary>
	static void Main(string[] args)
	{
		BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args,
			DefaultConfig.Instance.WithSummaryStyle(
				DefaultConfig.Instance.SummaryStyle.WithRatioStyle(RatioStyle.Trend)
			)
		);
	}
}