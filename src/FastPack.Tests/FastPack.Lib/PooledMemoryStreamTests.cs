using System;
using System.Buffers;
using System.IO;
using System.Threading.Tasks;
using FastPack.Lib;
using AwesomeAssertions;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
internal class PooledMemoryStreamTests
{
	private static byte[] CreateContent(int length)
	{
		byte[] content = new byte[length];
		for (int i = 0; i < length; i++)
			content[i] = (byte)(i % 251);
		return content;
	}

	private static void DirtyPool(int size)
	{
		byte[][] arrays = new byte[4][];
		for (int i = 0; i < arrays.Length; i++)
		{
			arrays[i] = ArrayPool<byte>.Shared.Rent(size);
			arrays[i].AsSpan().Fill(0xFF);
		}
		foreach (byte[] array in arrays)
			ArrayPool<byte>.Shared.Return(array);
	}

	[TestCase(0, 0, 1)]
	[TestCase(100, 100, 7)]
	[TestCase(100, 200_000, 4096)]
	[TestCase(PooledMemoryStream.ChunkSize, PooledMemoryStream.ChunkSize, 1000)]
	[TestCase(1_000_000, 300_000, 81920)]
	[TestCase(10, 3 * PooledMemoryStream.ChunkSize + 17, 3 * PooledMemoryStream.ChunkSize + 17)]
	public async Task Ensure_Written_Data_Is_Read_Back(int expectedLength, int length, int chunkSize)
	{
		byte[] content = CreateContent(length);
		await using PooledMemoryStream stream = new(expectedLength);

		for (int offset = 0; offset < length; offset += chunkSize)
		{
			int count = Math.Min(chunkSize, length - offset);
			if (offset / chunkSize % 2 == 0)
				stream.Write(content, offset, count);
			else
				await stream.WriteAsync(content.AsMemory(offset, count));
		}

		stream.Length.Should().Be(length);
		stream.Position.Should().Be(length);

		stream.Seek(0, SeekOrigin.Begin);
		MemoryStream readSync = new();
		byte[] buffer = new byte[chunkSize];
		int read;
		while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
			readSync.Write(buffer, 0, read);
		readSync.ToArray().Should().Equal(content);

		stream.Position = 0;
		MemoryStream readAsync = new();
		while ((read = await stream.ReadAsync(buffer.AsMemory())) > 0)
			readAsync.Write(buffer, 0, read);
		readAsync.ToArray().Should().Equal(content);

		stream.Position = 0;
		MemoryStream copied = new();
		await stream.CopyToAsync(copied);
		copied.ToArray().Should().Equal(content);
		stream.Position.Should().Be(length);
	}

	[Test]
	public void Ensure_Writes_Overwrite_And_Fill_Gaps_With_Zeros()
	{
		// The pool does not clear returned arrays. Fill it with non-zero arrays, so the stream gets such chunks and has to clear the gap itself.
		DirtyPool(10);
		DirtyPool(PooledMemoryStream.ChunkSize);
		using PooledMemoryStream stream = new(10);
		stream.Write(CreateContent(100));

		stream.Position = 50;
		stream.Write(new byte[] { 255, 255 });
		stream.Position = PooledMemoryStream.ChunkSize + 10;
		stream.WriteByte(7);

		stream.Length.Should().Be(PooledMemoryStream.ChunkSize + 11);
		byte[] result = new byte[stream.Length];
		stream.Position = 0;
		stream.ReadExactly(result);
		result.AsSpan(0, 50).ToArray().Should().Equal(CreateContent(50));
		result[50].Should().Be(255);
		result[51].Should().Be(255);
		result.AsSpan(52, 48).ToArray().Should().Equal(CreateContent(100).AsSpan(52, 48).ToArray());
		result.AsSpan(100, PooledMemoryStream.ChunkSize - 90).ToArray().Should().OnlyContain(b => b == 0);
		result[^1].Should().Be(7);
	}

	[Test]
	public void Ensure_Seek_Works_Relative_To_All_Origins()
	{
		using PooledMemoryStream stream = new();
		stream.Write(CreateContent(1000));

		stream.Seek(-10, SeekOrigin.End).Should().Be(990);
		stream.Seek(-90, SeekOrigin.Current).Should().Be(900);
		stream.Seek(5, SeekOrigin.Begin).Should().Be(5);
		stream.ReadByte().Should().Be(5);
		stream.Seek(2000, SeekOrigin.Begin);
		stream.ReadByte().Should().Be(-1);
	}

	[Test]
	public void Ensure_Use_After_Dispose_Throws()
	{
		PooledMemoryStream stream = new();
		stream.Write(CreateContent(10));
		stream.Dispose();
		stream.Dispose();

		stream.CanRead.Should().BeFalse();
		stream.CanWrite.Should().BeFalse();
		stream.CanSeek.Should().BeFalse();
		((Action)(() => stream.ReadByte())).Should().Throw<ObjectDisposedException>();
		((Action)(() => stream.WriteByte(1))).Should().Throw<ObjectDisposedException>();
		((Func<long>)(() => stream.Length)).Should().Throw<ObjectDisposedException>();
	}
}