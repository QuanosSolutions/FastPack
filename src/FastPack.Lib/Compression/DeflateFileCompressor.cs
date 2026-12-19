using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace FastPack.Lib.Compression;

public class DeflateFileCompressor : IFileCompressor
{
	public async Task DecompressFile(Stream sourceStream, Stream targetStream)
	{
		await using Stream stream = new DeflateStream(sourceStream, CompressionMode.Decompress);
		await stream.CopyToAsync(targetStream);
	}

	public async Task<byte[]> DecompressFile(Stream sourceStream)
	{
		await using Stream stream = new DeflateStream(sourceStream, CompressionMode.Decompress);
		MemoryStream memoryStream = new((int)sourceStream.Length);
		await stream.CopyToAsync(memoryStream);

		byte[] bytes = memoryStream.GetBuffer();
		Array.Resize(ref bytes, (int)memoryStream.Length); // this is benchmarked in MemoryStreamGetBytesComparison
		return bytes;
	}
	
	public async Task DecompressFileChunked(Stream sourceStream, int chunkSize, Func<ReadOnlyMemory<byte>, ValueTask> callback)
	{
		await using Stream stream = new DeflateStream(sourceStream, CompressionMode.Decompress);
		using var memoryOwner = MemoryPool<byte>.Shared.Rent(chunkSize);
		var slicedMemory = memoryOwner.Memory[..chunkSize];

		while (true)
		{
			var readCount = await stream.ReadAsync(slicedMemory);
			if(readCount is 0) break;
			await callback(slicedMemory[..readCount]);
		}
	}

	/// <summary>Files larger than this are compressed in blocks of this size in parallel.</summary>
	internal const int ParallelBlockSize = 1024 * 1024;

	private SemaphoreSlim _blockCompressionSlots = new(Environment.ProcessorCount);
	private int _maxDegreeOfParallelism = Environment.ProcessorCount;

	/// <summary>
	/// The maximum number of blocks compressed at the same time, over all files that this instance compresses at the same
	/// time. It also limits how many compressed blocks of one file wait to be written. Defaults to the number of logical cores.
	/// </summary>
	public int MaxDegreeOfParallelism
	{
		get => _maxDegreeOfParallelism;
		set
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
			_maxDegreeOfParallelism = value;
			_blockCompressionSlots = new SemaphoreSlim(value);
		}
	}

	public async Task<Stream> CompressFile(string inputDirectory, string inputFile, ushort compressionLevel, Stream targetStream = null)
	{
		bool inMemory = targetStream == null;
		targetStream ??= new MemoryStream();

		await using (Stream inputStream = new FileStream(Path.Combine(inputDirectory, inputFile), FileMode.Open, FileAccess.Read, FileShare.Read, Constants.BufferSize, Constants.OpenFileStreamsAsync))
		{
			if (inputStream.Length > ParallelBlockSize)
			{
				await CompressInParallelBlocks(inputStream, targetStream, (CompressionLevel) compressionLevel, MaxDegreeOfParallelism, _blockCompressionSlots);
			}
			else
			{
				await using DeflateStream deflateStream = new(targetStream, (CompressionLevel) compressionLevel, true);
				await inputStream.CopyToAsync(deflateStream, Constants.GetBufferSize(inputStream.Length));
			}
		}

		return inMemory ? targetStream : null;
	}

	/// <summary>
	/// Compresses the input in blocks of <see cref="ParallelBlockSize"/> in parallel and writes them in order. Every block
	/// is compressed on its own. All blocks but the last end with a sync flush, which ends them on a byte boundary without
	/// marking them as the last block. The result is one regular deflate stream, which every deflate decompressor reads.
	/// Back references never cross a block boundary, so it is slightly larger than with one compressor.
	/// </summary>
	/// <param name="maxPendingBlocks">How many blocks of this input are compressed or wait to be written at the same time.</param>
	/// <param name="compressionSlots">Limits the blocks compressed at the same time, shared with other inputs compressed at the same time.</param>
	internal static async Task CompressInParallelBlocks(Stream inputStream, Stream targetStream, CompressionLevel compressionLevel, int maxPendingBlocks, SemaphoreSlim compressionSlots)
	{
		Queue<Task<MemoryStream>> pendingBlocks = new();
		byte[] block = null;
		byte[] nextBlock = null;
		try
		{
			// The next block is read before the current one is compressed, so it is known whether the current one is the last.
			(block, int blockLength) = await ReadBlock(inputStream);
			while (true)
			{
				(nextBlock, int nextBlockLength) = await ReadBlock(inputStream);
				bool isLastBlock = nextBlockLength == 0;

				await compressionSlots.WaitAsync();
				byte[] currentBlock = block;
				int currentBlockLength = blockLength;
				block = null; // the task returns it to the pool
				pendingBlocks.Enqueue(Task.Run(() => CompressBlock(currentBlock, currentBlockLength, compressionLevel, isLastBlock, compressionSlots)));
				if (pendingBlocks.Count >= maxPendingBlocks)
					await WriteBlock(await pendingBlocks.Dequeue(), targetStream);

				if (isLastBlock)
					break;
				(block, blockLength) = (nextBlock, nextBlockLength);
				nextBlock = null;
			}

			while (pendingBlocks.Count > 0)
				await WriteBlock(await pendingBlocks.Dequeue(), targetStream);
		}
		finally
		{
			if (block != null)
				ArrayPool<byte>.Shared.Return(block);
			if (nextBlock != null)
				ArrayPool<byte>.Shared.Return(nextBlock);

			// After an error, wait for the blocks that are still being compressed, so their buffers are returned. Their
			// exceptions are observed here, the first error is the one that is thrown.
			foreach (Task<MemoryStream> pendingBlock in pendingBlocks)
				await pendingBlock.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
		}
	}

	private static async Task<(byte[] Block, int Length)> ReadBlock(Stream inputStream)
	{
		byte[] block = ArrayPool<byte>.Shared.Rent(ParallelBlockSize);
		try
		{
			return (block, await inputStream.ReadAtLeastAsync(block.AsMemory(0, ParallelBlockSize), ParallelBlockSize, false));
		}
		catch
		{
			ArrayPool<byte>.Shared.Return(block);
			throw;
		}
	}

	private static MemoryStream CompressBlock(byte[] block, int blockLength, CompressionLevel compressionLevel, bool isLastBlock, SemaphoreSlim compressionSlots)
	{
		try
		{
			MemoryStream compressedBlock = new(blockLength / 2);
			DeflateStream deflateStream = new(compressedBlock, compressionLevel, true);
			deflateStream.Write(block, 0, blockLength);
			if (isLastBlock)
			{
				deflateStream.Dispose();
				return compressedBlock;
			}

			deflateStream.Flush();
			long flushedLength = compressedBlock.Length;
			// Disposing ends this deflate stream with a last block, which is cut off again.
			deflateStream.Dispose();
			compressedBlock.SetLength(flushedLength);
			return compressedBlock;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(block);
			compressionSlots.Release();
		}
	}

	private static async Task WriteBlock(MemoryStream compressedBlock, Stream targetStream)
	{
		await targetStream.WriteAsync(compressedBlock.GetBuffer().AsMemory(0, (int)compressedBlock.Length));
	}

	public ushort GetDefaultCompressionLevel()
	{
		return (ushort) CompressionLevel.Optimal;
	}

	public IDictionary<ushort, string> GetCompressionLevelValuesWithNames()
	{
		Dictionary<ushort, string> result = new();

		foreach (CompressionLevel compressionLevel in Enum.GetValues(typeof(CompressionLevel)))
			result[(ushort) compressionLevel] = compressionLevel.ToString();

		return result;
	}
}