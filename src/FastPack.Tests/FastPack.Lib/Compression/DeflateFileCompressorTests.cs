using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using FastPack.Lib.Compression;
using FastPack.TestFramework;
using AwesomeAssertions;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib.Compression;

[TestFixture]
public class DeflateFileCompressorTests
{
	[Test]
	public void Ensure_GetDefaultCompressionLevel_Works()
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();

		// act
		ushort compressionLevel = fileCompressor.GetDefaultCompressionLevel();

		// assert
		compressionLevel.Should().Be((ushort)CompressionLevel.Optimal);
	}

	[Test]
	public void Ensure_GetCompressionLevelValuesWithNames_Works()
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();

		// act
		IDictionary<ushort, string> compressionLevelValuesWithNames = fileCompressor.GetCompressionLevelValuesWithNames();

		// assert
		foreach (CompressionLevel compressionLevel in Enum.GetValues(typeof(CompressionLevel)))
		{
			compressionLevelValuesWithNames.Should().ContainKey((ushort)compressionLevel);
			compressionLevelValuesWithNames[(ushort)compressionLevel].Should().Be(compressionLevel.ToString());
		}
	}

	[Test]
	public async Task Ensure_CompressFile_Works_In_Memory()
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();

		await TestUtil.UseRandomTempDirectory(async tempDirectory =>
		{
			string testFileName = "test.txt";
			string fileToCompress = Path.Combine(tempDirectory, testFileName);
			string stringToCompress = "test test test test test test test test test test";
			await File.WriteAllTextAsync(fileToCompress, stringToCompress);

			// act
			Stream compressedStream = await fileCompressor.CompressFile(tempDirectory, testFileName, (ushort)CompressionLevel.Optimal);

			// assert
			compressedStream.Should().NotBeNull();
			compressedStream.Should().BeOfType<MemoryStream>();
			compressedStream.Length.Should().BeLessThan(stringToCompress.Length);
		});
	}

	[Test]
	public async Task Ensure_CompressFile_Works_With_Target_Stream()
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();

		await TestUtil.UseRandomTempDirectory(async tempDirectory =>
		{
			string testFileName = "test.txt";
			string fileToCompress = Path.Combine(tempDirectory, testFileName);
			string stringToCompress = "test test test test test test test test test test";
			await File.WriteAllTextAsync(fileToCompress, stringToCompress);
			await using MemoryStream memoryStream = new MemoryStream();

			// act
			Stream compressedStream = await fileCompressor.CompressFile(tempDirectory, testFileName, (ushort)CompressionLevel.Optimal, memoryStream);

			// assert
			compressedStream.Should().BeNull();
			memoryStream.Length.Should().BeGreaterThan(0);
			memoryStream.Length.Should().BeLessThan(stringToCompress.Length);
		});
	}

	[Test]
	public async Task Ensure_DecompressFile_Without_Target_Stream_Works()
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();
		string stringToCompress = "test test test test test test test test test test";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(stringToCompress);
		await using MemoryStream initialMemoryStream = new MemoryStream();
		initialMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
		initialMemoryStream.Position = 0;
		await using MemoryStream compressedStream = new MemoryStream();
		await using (DeflateStream deflateStream = new(compressedStream, CompressionLevel.Optimal, true))
		{
			await initialMemoryStream.CopyToAsync(deflateStream);
		}
		compressedStream.Position = 0;

		// act
		byte[] decompressedBytes = await fileCompressor.DecompressFile(compressedStream);

		// assert
		decompressedBytes.Should().NotBeNull();
		decompressedBytes.Length.Should().Be(stringAsBytes.Length);
		System.Text.Encoding.UTF8.GetString(decompressedBytes).Should().Be(stringToCompress);
	}

	[Test]
	public async Task Ensure_DecompressFile_With_Target_Stream_Works()
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();
		string stringToCompress = "test test test test test test test test test test";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(stringToCompress);
		await using MemoryStream initialMemoryStream = new MemoryStream();
		initialMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
		initialMemoryStream.Position = 0;
		await using MemoryStream compressedStream = new MemoryStream();
		await using (DeflateStream deflateStream = new(compressedStream, CompressionLevel.Optimal, true))
		{
			await initialMemoryStream.CopyToAsync(deflateStream);
		}
		compressedStream.Position = 0;
		await using MemoryStream targetStream = new MemoryStream();

		// act
		await fileCompressor.DecompressFile(compressedStream, targetStream);

		// assert
		targetStream.Position = 0;
		targetStream.Length.Should().Be(stringAsBytes.Length);
		System.Text.Encoding.UTF8.GetString(targetStream.GetBuffer(), 0, (int)targetStream.Length).Should().Be(stringToCompress);
	}

	private static byte[] CreateMixedContent(int length)
	{
		// compressible text with random parts, so the blocks compress differently
		Random random = new(4711);
		byte[] content = new byte[length];
		for (int i = 0; i < length; i++)
			content[i] = i / 1000 % 3 == 2 ? (byte)random.Next(256) : (byte)('a' + i % 17);
		return content;
	}

	[TestCase(1, 1)]
	[TestCase(DeflateFileCompressor.ParallelBlockSize, 4)]
	[TestCase(DeflateFileCompressor.ParallelBlockSize + 1, 4)]
	[TestCase(3 * DeflateFileCompressor.ParallelBlockSize, 1)]
	[TestCase(3 * DeflateFileCompressor.ParallelBlockSize, 2)]
	[TestCase(5 * DeflateFileCompressor.ParallelBlockSize + 12345, 32)]
	public async Task Ensure_Parallel_Blocks_Form_One_Deflate_Stream(int length, int maxParallelBlocks)
	{
		// arrange
		byte[] content = CreateMixedContent(length);
		MemoryStream targetStream = new();

		// act
		SemaphoreSlim compressionSlots = new(maxParallelBlocks);
		await DeflateFileCompressor.CompressInParallelBlocks(new MemoryStream(content), targetStream, CompressionLevel.Optimal, maxParallelBlocks, compressionSlots);

		// assert
		targetStream.Position = 0;
		await using DeflateStream deflateStream = new(targetStream, CompressionMode.Decompress);
		MemoryStream decompressed = new();
		await deflateStream.CopyToAsync(decompressed);
		decompressed.ToArray().Should().Equal(content);
		compressionSlots.CurrentCount.Should().Be(maxParallelBlocks);
	}

	[Test]
	public async Task Ensure_Parallel_Blocks_Release_Compression_Slots_After_A_Read_Error()
	{
		// arrange
		SemaphoreSlim compressionSlots = new(2);
		Stream failingStream = new FailingReadStream(CreateMixedContent(5 * DeflateFileCompressor.ParallelBlockSize), 3 * DeflateFileCompressor.ParallelBlockSize);

		// act
		Func<Task> act = () => DeflateFileCompressor.CompressInParallelBlocks(failingStream, new MemoryStream(), CompressionLevel.Optimal, 4, compressionSlots);

		// assert
		await act.Should().ThrowAsync<IOException>();
		compressionSlots.CurrentCount.Should().Be(2);
	}

	[Test]
	public void Ensure_MaxDegreeOfParallelism_Must_Be_Positive()
	{
		// arrange
		DeflateFileCompressor fileCompressor = new();

		// act
		Action act = () => fileCompressor.MaxDegreeOfParallelism = 0;

		// assert
		act.Should().Throw<ArgumentOutOfRangeException>();
		fileCompressor.MaxDegreeOfParallelism.Should().Be(Environment.ProcessorCount);
	}

	[TestCase(1)]
	[TestCase(3)]
	public async Task Ensure_CompressFile_Output_Does_Not_Depend_On_MaxDegreeOfParallelism(int maxDegreeOfParallelism)
	{
		// arrange
		byte[] content = CreateMixedContent(4 * DeflateFileCompressor.ParallelBlockSize + 3);

		await TestUtil.UseRandomTempDirectory(async tempDirectory =>
		{
			await File.WriteAllBytesAsync(Path.Combine(tempDirectory, "test.bin"), content);

			// act
			Stream defaultStream = await new DeflateFileCompressor().CompressFile(tempDirectory, "test.bin", (ushort)CompressionLevel.Optimal);
			Stream limitedStream = await new DeflateFileCompressor { MaxDegreeOfParallelism = maxDegreeOfParallelism }.CompressFile(tempDirectory, "test.bin", (ushort)CompressionLevel.Optimal);

			// assert
			((MemoryStream)limitedStream).ToArray().Should().Equal(((MemoryStream)defaultStream).ToArray());
		});
	}

	/// <summary>Reads like a <see cref="MemoryStream"/> until <c>failAfter</c> bytes were read, then throws.</summary>
	private class FailingReadStream(byte[] content, int failAfter) : MemoryStream(content)
	{
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			if (Position >= failAfter)
				throw new IOException("Simulated read error");
			return base.ReadAsync(buffer[..Math.Min(buffer.Length, failAfter - (int)Position)], cancellationToken);
		}
	}

	[TestCase(DeflateFileCompressor.ParallelBlockSize)]
	[TestCase(2 * DeflateFileCompressor.ParallelBlockSize + 7)]
	public async Task Ensure_CompressFile_Round_Trips_Files_Around_The_Block_Size(int length)
	{
		// arrange
		IFileCompressor fileCompressor = new DeflateFileCompressor();
		byte[] content = CreateMixedContent(length);

		await TestUtil.UseRandomTempDirectory(async tempDirectory =>
		{
			await File.WriteAllBytesAsync(Path.Combine(tempDirectory, "test.bin"), content);

			// act
			Stream compressedStream = await fileCompressor.CompressFile(tempDirectory, "test.bin", (ushort)CompressionLevel.Optimal);
			MemoryStream fileTargetStream = new();
			await fileCompressor.CompressFile(tempDirectory, "test.bin", (ushort)CompressionLevel.Optimal, fileTargetStream);

			// assert
			compressedStream.Position = 0;
			(await fileCompressor.DecompressFile(compressedStream)).Should().Equal(content);
			fileTargetStream.ToArray().Should().Equal(((MemoryStream)compressedStream).ToArray());
		});
	}
}