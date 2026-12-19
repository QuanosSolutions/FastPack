using BenchmarkDotNet.Attributes;
using FastPack.Benchmarks.EndToEnd;
using FastPack.Lib;
using FastPack.Lib.Hashing;

namespace FastPack.Benchmarks.Hashing;

public enum HashLibrary
{
	Standart,
	SystemIoHashing
}

/// <summary>
/// Hashes all files of a benchmark scenario the way packing does: every file is opened with
/// <see cref="CryptoUtil.CalculateFileHash"/>, on all logical cores or on one. The files are in the file system cache
/// after the first iteration, so this measures the hashing and reading from the cache, not the disk.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class HashFilesBenchmarks
{
	private string[] _files = null!;
	private IHashProvider _hashProvider = null!;

	[Params(Scenario.ManySmallFiles, Scenario.FewLargeFiles)]
	public Scenario Scenario { get; set; }

	[Params(HashLibrary.Standart, HashLibrary.SystemIoHashing)]
	public HashLibrary Library { get; set; }

	[Params(1, 0)] // 0: all logical cores
	public int Parallelism { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		_files = Directory.GetFiles(BenchmarkData.GetSourceDirectory(Scenario), "*", SearchOption.AllDirectories);
		_hashProvider = Library == HashLibrary.Standart ? new StandartProvider() : new SystemIoHashingProvider();
	}

	[Benchmark]
	public async Task<int> HashAllFiles()
	{
		int count = 0;
		await Parallel.ForEachAsync(_files, new ParallelOptions { MaxDegreeOfParallelism = Parallelism == 0 ? Environment.ProcessorCount : Parallelism }, async (file, _) => {
			if ((await CryptoUtil.CalculateFileHash(_hashProvider, file)).Length > 0)
				Interlocked.Increment(ref count);
		});
		return count;
	}

	private sealed class StandartProvider : IHashProvider
	{
		public async Task<string> CalculateHash(Stream stream) => (await Standart.Hash.xxHash.xxHash64.ComputeHashAsync(stream, 512 * 1024)).ToString();
		public string HashBytesToString(ReadOnlySpan<byte> bytes) => throw new NotSupportedException();
		public byte[] HashStringToBytes(ReadOnlySpan<char> chars) => throw new NotSupportedException();
		public int GetHashSizeInBytes() => sizeof(ulong);
	}

	private sealed class SystemIoHashingProvider : IHashProvider
	{
		public async Task<string> CalculateHash(Stream stream) => (await XxHash64LibraryBenchmarks.HashStreamWithSystemIoHashing(stream)).ToString();
		public string HashBytesToString(ReadOnlySpan<byte> bytes) => throw new NotSupportedException();
		public byte[] HashStringToBytes(ReadOnlySpan<char> chars) => throw new NotSupportedException();
		public int GetHashSizeInBytes() => sizeof(ulong);
	}
}