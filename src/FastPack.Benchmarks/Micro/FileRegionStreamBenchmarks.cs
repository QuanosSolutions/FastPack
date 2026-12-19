using System.IO.Compression;
using BenchmarkDotNet.Attributes;
using FastPack.Benchmarks.EndToEnd;
using FastPack.Lib;
using Microsoft.Win32.SafeHandles;

namespace FastPack.Benchmarks.Micro;

/// <summary>
/// Decompresses deflate entries of an archive-like file through <see cref="FileRegionStream"/>, the way the
/// unpacker reads file data: one shared async file handle, a FileRegionStream per entry and a DeflateStream.
/// The entry is read either through a BufferedStream or through the pooled buffer of the FileRegionStream.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class FileRegionStreamBenchmarks
{
	private string _filePath = null!;
	private readonly List<(long Index, long Size)> _entries = new();

	[Params(4 * 1024, 1024 * 1024)]
	public int EntrySize { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		_filePath = Path.Combine(BenchmarkData.CreateEmptyWorkDirectory("fileregionstream"), "data.bin");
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

	[Benchmark(Baseline = true)]
	public async Task<long> DecompressAllEntries()
	{
		long total = 0;
		byte[] buffer = new byte[2 * 1024 * 1024];
		using SafeFileHandle fileHandle = File.OpenHandle(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);
		foreach ((long index, long size) in _entries)
		{
			await using FileRegionStream regionStream = new(fileHandle, index, size);
			await using BufferedStream bufferedStream = new(regionStream, Constants.GetBufferSize(size));
			await using DeflateStream deflateStream = new(bufferedStream, CompressionMode.Decompress);
			int read;
			while ((read = await deflateStream.ReadAsync(buffer)) > 0)
				total += read;
		}
		return total;
	}

	[Benchmark]
	public async Task<long> DecompressAllEntriesWithPooledBuffer()
	{
		long total = 0;
		byte[] buffer = new byte[2 * 1024 * 1024];
		using SafeFileHandle fileHandle = File.OpenHandle(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);
		foreach ((long index, long size) in _entries)
		{
			await using FileRegionStream regionStream = new(fileHandle, index, size, Constants.GetBufferSize(size));
			await using DeflateStream deflateStream = new(regionStream, CompressionMode.Decompress);
			int read;
			while ((read = await deflateStream.ReadAsync(buffer)) > 0)
				total += read;
		}
		return total;
	}
}