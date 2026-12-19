using BenchmarkDotNet.Attributes;
using FastPack.Lib;
using FastPack.Lib.Actions;
using FastPack.Lib.ManifestManagement;
using FastPack.Lib.Options;

namespace FastPack.Benchmarks.EndToEnd;

/// <summary>
/// Unpacks an archive (created once in the global setup) with the public <see cref="UnpackAction"/> API.
/// Covers the archive read path (FileRegionStream, buffer sizes) and the scheduling of the unpack work.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class UnpackBenchmarks
{
	private string _workDirectory = null!;
	private string _archivePath = null!;
	private string _outputDirectory = null!;

	[Params(Scenario.ManySmallFiles, Scenario.MediumFiles, Scenario.FewLargeFiles)]
	public Scenario Scenario { get; set; }

	[Params(OptimizeForCopyOnWriteFilesystem.Off, OptimizeForCopyOnWriteFilesystem.On)]
	public OptimizeForCopyOnWriteFilesystem CopyOnWrite { get; set; }

	[GlobalSetup]
	public async Task GlobalSetup()
	{
		_workDirectory = BenchmarkData.CreateEmptyWorkDirectory("unpack");
		_archivePath = Path.Combine(_workDirectory, "archive.fup");
		await new PackAction(BenchmarkLogger.Create(), new PackOptions {
			InputDirectoryPath = BenchmarkData.GetSourceDirectory(Scenario),
			OutputFilePath = _archivePath,
			CompressionAlgorithm = CompressionAlgorithm.Deflate,
			MaxMemory = 2L * 1024 * 1024 * 1024,
			QuietMode = true
		}).Run();
	}

	[IterationSetup]
	public void IterationSetup() => _outputDirectory = Path.Combine(_workDirectory, "out-" + Guid.NewGuid().ToString("N"));

	[IterationCleanup]
	public void IterationCleanup() => BenchmarkData.DeleteDirectory(_outputDirectory);

	[GlobalCleanup]
	public void GlobalCleanup() => BenchmarkData.DeleteDirectory(_workDirectory);

	[Benchmark]
	public async Task<int> Unpack()
	{
		return await new UnpackAction(BenchmarkLogger.Create(), new UnpackOptions {
			InputFilePath = _archivePath,
			OutputDirectoryPath = _outputDirectory,
			OptimizeForCopyOnWriteFilesystem = CopyOnWrite,
			IgnoreDiskSpaceCheck = true,
			QuietMode = true
		}).Run();
	}
}