using BenchmarkDotNet.Attributes;
using FastPack.Lib;
using FastPack.Lib.Actions;
using FastPack.Lib.Logging;
using FastPack.Lib.ManifestManagement;
using FastPack.Lib.Options;

namespace FastPack.Benchmarks.EndToEnd;

/// <summary>
/// Compares two archives of the ManySmallFiles scenario (200 removed, 200 changed, 100 added files)
/// with and without extraction of the differences.
/// </summary>
[Config(typeof(VeryLongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class DiffBenchmarks
{
	private string _workDirectory = null!;
	private string _firstArchivePath = null!;
	private string _secondArchivePath = null!;
	private string _extractionDirectory = null!;

	[Params(false, true)]
	public bool Extract { get; set; }

	[GlobalSetup]
	public async Task GlobalSetup()
	{
		_workDirectory = BenchmarkData.CreateEmptyWorkDirectory("diff");
		_firstArchivePath = Path.Combine(_workDirectory, "first.fup");
		_secondArchivePath = Path.Combine(_workDirectory, "second.fup");
		await Pack(BenchmarkData.GetSourceDirectory(Scenario.ManySmallFiles), _firstArchivePath);
		await Pack(BenchmarkData.GetModifiedSourceDirectory(Scenario.ManySmallFiles), _secondArchivePath);
	}

	private static async Task Pack(string sourceDirectory, string archivePath)
	{
		await new PackAction(BenchmarkLogger.Create(), new PackOptions {
			InputDirectoryPath = sourceDirectory,
			OutputFilePath = archivePath,
			MaxMemory = 2L * 1024 * 1024 * 1024,
			QuietMode = true
		}).Run();
	}

	[IterationSetup]
	public void IterationSetup() => _extractionDirectory = Path.Combine(_workDirectory, "extract-" + Guid.NewGuid().ToString("N"));

	[IterationCleanup]
	public void IterationCleanup() => BenchmarkData.DeleteDirectory(_extractionDirectory);

	[GlobalCleanup]
	public void GlobalCleanup() => BenchmarkData.DeleteDirectory(_workDirectory);

	[Benchmark]
	public async Task<int> Diff()
	{
		return await new DiffAction(BenchmarkLogger.Create(), new DiffOptions {
			FirstFilePath = _firstArchivePath,
			SecondFilePath = _secondArchivePath,
			DiffSettings = DiffOptions.DiffSetting.Size,
			OutputFormat = OutputFormat.Json,
			ExtractionEnabled = Extract,
			ExtractionDirectoryPath = _extractionDirectory
		}) {
			ProcessAbstraction = new NoProcessAbstraction() // do not open the explorer after extraction
		}.Run();
	}

	private class NoProcessAbstraction : IProcessAbstraction
	{
		public void Start(string fileName, string arguments)
		{
		}
	}
}