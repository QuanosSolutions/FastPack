using BenchmarkDotNet.Attributes;
using FastPack.Lib.Actions;
using FastPack.Lib.ManifestManagement;
using FastPack.Lib.Options;

namespace FastPack.Benchmarks.EndToEnd;

/// <summary>
/// Packs a generated directory with the public <see cref="PackAction"/> API.
/// ManySmallFiles + NoCompression mainly stresses the producer/consumer pipeline and archive writing.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class PackBenchmarks
{
	private string _sourceDirectory = null!;
	private string _workDirectory = null!;
	private string _archivePath = null!;

	[Params(Scenario.ManySmallFiles, Scenario.MediumFiles, Scenario.FewLargeFiles)]
	public Scenario Scenario { get; set; }

	[Params(CompressionAlgorithm.Deflate, CompressionAlgorithm.NoCompression)]
	public CompressionAlgorithm Compression { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		_sourceDirectory = BenchmarkData.GetSourceDirectory(Scenario);
		_workDirectory = BenchmarkData.CreateEmptyWorkDirectory("pack");
		_archivePath = Path.Combine(_workDirectory, "archive.fup");
	}

	[IterationCleanup]
	public void IterationCleanup() => File.Delete(_archivePath);

	[GlobalCleanup]
	public void GlobalCleanup() => BenchmarkData.DeleteDirectory(_workDirectory);

	[Benchmark]
	public async Task<int> Pack()
	{
		return await new PackAction(BenchmarkLogger.Create(), new PackOptions {
			InputDirectoryPath = _sourceDirectory,
			OutputFilePath = _archivePath,
			CompressionAlgorithm = Compression,
			MaxMemory = 2L * 1024 * 1024 * 1024, // fixed value instead of 80 % of the available memory for reproducibility
			QuietMode = true
		}).Run();
	}
}