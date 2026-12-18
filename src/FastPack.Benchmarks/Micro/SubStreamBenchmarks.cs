using System.IO.Compression;
using BenchmarkDotNet.Attributes;
using FastPack.Benchmarks.EndToEnd;
using FastPack.Lib;

namespace FastPack.Benchmarks.Micro;

/// <summary>
/// Decompresses deflate entries of an archive-like file through <see cref="SubStream"/>, the way the
/// unpacker reads file data: one FileStream per entry (4 KiB buffer, async) wrapped in a SubStream and a DeflateStream.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class SubStreamBenchmarks
{
	private string _filePath = null!;
	private readonly List<(long Index, long Size)> _entries = new();

	[Params(4 * 1024, 1024 * 1024)]
	public int EntrySize { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		_filePath = Path.Combine(BenchmarkData.CreateEmptyWorkDirectory("substream"), "data.bin");
		Random random = new(42);
		int entryCount = (int)Math.Max(16, 64L * 1024 * 1024 / EntrySize / 4);
		using FileStream fileStream = File.Create(_filePath);
		for (int i = 0; i < entryCount; i++)
		{
			long index = fileStream.Position;
			using (DeflateStream deflateStream = new(fileStream, CompressionLevel.Fastest, true))
				deflateStream.Write(BenchmarkData.CreateCompressibleContent(random, EntrySize));
			_entries.Add((index, fileStream.Position - index));
		}
	}

	[GlobalCleanup]
	public void GlobalCleanup() => BenchmarkData.DeleteDirectory(Path.GetDirectoryName(_filePath)!);

	[Benchmark]
	public async Task<long> DecompressAllEntries()
	{
		long total = 0;
		byte[] buffer = new byte[2 * 1024 * 1024];
		foreach ((long index, long size) in _entries)
		{
			await using FileStream fileStream = new(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read, Constants.BufferSize, true);
			await using SubStream subStream = new(fileStream, index, size);
			await using DeflateStream deflateStream = new(subStream, CompressionMode.Decompress);
			int read;
			while ((read = await deflateStream.ReadAsync(buffer)) > 0)
				total += read;
		}
		return total;
	}
}