using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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

	public async Task<Stream> CompressFile(string inputDirectory, string inputFile, ushort compressionLevel, Stream targetStream = null)
	{
		bool inMemory = targetStream == null;
		targetStream ??= new MemoryStream();

		await using (Stream inputStream = new FileStream(Path.Combine(inputDirectory, inputFile), FileMode.Open, FileAccess.Read, FileShare.Read, Constants.BufferSize, Constants.OpenFileStreamsAsync))
		{
			if (inputStream.Length > ParallelBlockSize)
			{
				await CompressInParallelBlocks(inputStream, targetStream, (CompressionLevel) compressionLevel, Environment.ProcessorCount);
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
	internal static async Task CompressInParallelBlocks(Stream inputStream, Stream targetStream, CompressionLevel compressionLevel, int maxParallelBlocks)
	{
		Queue<Task<MemoryStream>> pendingBlocks = new();
		try
		{
			// The next block is read before the current one is compressed, so it is known whether the current one is the last.
			(byte[] block, int blockLength) = await ReadBlock(inputStream);
			while (true)
			{
				(byte[] nextBlock, int nextBlockLength) = await ReadBlock(inputStream);
				bool isLastBlock = nextBlockLength == 0;
				byte[] currentBlock = block;
				int currentBlockLength = blockLength;
				pendingBlocks.Enqueue(Task.Run(() => CompressBlock(currentBlock, currentBlockLength, compressionLevel, isLastBlock)));
				if (pendingBlocks.Count >= maxParallelBlocks)
					await WriteBlock(await pendingBlocks.Dequeue(), targetStream);

				if (isLastBlock)
				{
					ArrayPool<byte>.Shared.Return(nextBlock);
					break;
				}
				(block, blockLength) = (nextBlock, nextBlockLength);
			}

			while (pendingBlocks.Count > 0)
				await WriteBlock(await pendingBlocks.Dequeue(), targetStream);
		}
		finally
		{
			// After an error, wait for the blocks that are still being compressed, so their buffers are returned.
			foreach (Task<MemoryStream> pendingBlock in pendingBlocks)
				await pendingBlock.ContinueWith(_ => { }, TaskScheduler.Default);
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

	private static MemoryStream CompressBlock(byte[] block, int blockLength, CompressionLevel compressionLevel, bool isLastBlock)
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