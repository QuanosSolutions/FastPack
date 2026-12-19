using System.Buffers;
using System.IO.Hashing;
using BenchmarkDotNet.Attributes;

namespace FastPack.Benchmarks.Hashing;

/// <summary>
/// Compares the XXH64 implementation of Standart.Hash.xxHash, which FastPack uses, with System.IO.Hashing on data in
/// memory: hashing a whole buffer at once, and reading a stream in 512 KiB blocks like FastPack does.
/// XXH3 is not compatible with the hashes in existing archives and is only measured for comparison.
/// </summary>
[MemoryDiagnoser]
public class XxHash64LibraryBenchmarks
{
	private const int StreamBufferSize = 512 * 1024;
	private byte[] _data = null!;
	private System.IO.MemoryStream _stream = null!;

	[Params(16, 1024, 64 * 1024, 1024 * 1024, 16 * 1024 * 1024, 256 * 1024 * 1024)]
	public int Size { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		_data = new byte[Size];
		new Random(42).NextBytes(_data);
		_stream = new System.IO.MemoryStream(_data, false);
	}

	[Benchmark(Baseline = true)]
	public ulong Standart_Buffer() => Standart.Hash.xxHash.xxHash64.ComputeHash(_data, _data.Length);

	[Benchmark]
	public ulong SystemIoHashing_Buffer() => XxHash64.HashToUInt64(_data);

	[Benchmark]
	public ulong SystemIoHashing_XxHash3_Buffer() => XxHash3.HashToUInt64(_data);

	[Benchmark]
	public async Task<ulong> Standart_Stream()
	{
		_stream.Position = 0;
		return await Standart.Hash.xxHash.xxHash64.ComputeHashAsync(_stream, StreamBufferSize);
	}

	[Benchmark]
	public async Task<ulong> SystemIoHashing_Stream()
	{
		_stream.Position = 0;
		return await HashStreamWithSystemIoHashing(_stream);
	}

	internal static async Task<ulong> HashStreamWithSystemIoHashing(Stream stream)
	{
		XxHash64 hash = new();
		byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
		try
		{
			int read;
			while ((read = await stream.ReadAsync(buffer.AsMemory(0, StreamBufferSize))) > 0)
				hash.Append(buffer.AsSpan(0, read));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
		return hash.GetCurrentHashAsUInt64();
	}
}