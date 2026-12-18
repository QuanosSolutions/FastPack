using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FastPack.Lib;
using AwesomeAssertions;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
internal class SubStreamTests
{
	[Test]
	public async Task Ensure_SubStream_Works()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);
		await using MemoryStream parentMemoryStream = new MemoryStream();
		parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
		parentMemoryStream.Position = 0;

		// act
		await using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
		MemoryStream memoryStream = new((int)subStream.Length);
		await subStream.CopyToAsync(memoryStream);

		// assert
		System.Text.Encoding.UTF8.GetString(memoryStream.GetBuffer(), 0, (int)memoryStream.Length).Should().Be("test");
	}

	[Test]
	public async Task Ensure_Position_Get_Works()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);
		await using MemoryStream parentMemoryStream = new MemoryStream();
		parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
		parentMemoryStream.Position = 0;
		await using Stream subStream = new SubStream(parentMemoryStream, 10, 4);

		// act

		// assert
		subStream.Position.Should().Be(0);
	}

	[Test]
	public async Task Ensure_CanRead_Is_True()
	{
		// arrange
		await using MemoryStream parentMemoryStream = new MemoryStream();
		await using Stream subStream = new SubStream(parentMemoryStream, 10, 4);

		// act

		// assert
		subStream.CanRead.Should().Be(true);
	}

	[Test]
	public async Task Ensure_CanSeek_Is_False()
	{
		// arrange
		await using MemoryStream parentMemoryStream = new MemoryStream();
		await using Stream subStream = new SubStream(parentMemoryStream, 10, 4);

		// act

		// assert
		subStream.CanSeek.Should().Be(false);
	}

	[Test]
	public async Task Ensure_CanWrite_Is_False()
	{
		// arrange
		await using MemoryStream parentMemoryStream = new MemoryStream();
		await using Stream subStream = new SubStream(parentMemoryStream, 10, 4);

		// act

		// assert
		subStream.CanWrite.Should().Be(false);
	}

	[Test]
	public void Ensure_Position_Set_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		// act
		Action act = () =>
		{
			using MemoryStream parentMemoryStream = new MemoryStream();
			parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
			parentMemoryStream.Position = 0;
			using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
			subStream.Position = 1;
		};

		// assert
		act.Should().Throw<NotSupportedException>().WithMessage("Seeking is not supported!");
	}

	[Test]
	public void Ensure_Seek_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		// act
		Action act = () =>
		{
			using MemoryStream parentMemoryStream = new MemoryStream();
			parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
			parentMemoryStream.Position = 0;
			using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
			subStream.Seek(1, SeekOrigin.Begin);
		};

		// assert
		act.Should().Throw<NotSupportedException>().WithMessage("Seeking is not supported.");
	}

	[Test]
	public void Ensure_SetLength_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		// act
		Action act = () =>
		{
			using MemoryStream parentMemoryStream = new MemoryStream();
			parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
			parentMemoryStream.Position = 0;
			using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
			subStream.SetLength(1);
		};

		// assert
		act.Should().Throw<NotSupportedException>().WithMessage("SetLength requires seeking and writing, which is not supported.");
	}

	[Test]
	public void Ensure_Write_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		// act
		Action act = () =>
		{
			using MemoryStream parentMemoryStream = new MemoryStream();
			parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
			parentMemoryStream.Position = 0;
			using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
			subStream.Write(null, 1, 1);
		};

		// assert
		act.Should().Throw<NotSupportedException>().WithMessage("Writing is not supported.");
	}

	[Test]
	public void Ensure_Flush_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		// act
		Action act = () =>
		{
			using MemoryStream parentMemoryStream = new MemoryStream();
			parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
			parentMemoryStream.Position = 0;
			using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
			subStream.Flush();
		};

		// assert
		act.Should().Throw<NotSupportedException>().WithMessage("Writing is not supported.");
	}

	[Test]
	public void Ensure_Disposed_Parent_Stream_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		MemoryStream parentMemoryStream;
		using (parentMemoryStream = new MemoryStream())
		{
			parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
			parentMemoryStream.Position = 0;
		}

		// act
		Action act = () =>
		{
			using Stream subStream = new SubStream(parentMemoryStream, 10, 4);
			byte[] buffer = new byte[4];
			int read = subStream.Read(buffer, 0, 4);
		};

		// assert
		act.Should().Throw<NotSupportedException>().WithMessage("Can not read!");
	}

	[Test]
	public void Ensure_Disposed_Stream_Throws_Exception()
	{
		// arrange
		string testString = "This is a test.";
		byte[] stringAsBytes = System.Text.Encoding.UTF8.GetBytes(testString);

		MemoryStream parentMemoryStream = new MemoryStream();
		parentMemoryStream.Write(stringAsBytes, 0, stringAsBytes.Length);
		parentMemoryStream.Position = 0;

		// act
		Action act = () =>
		{
			Stream subStream;
			using (subStream = new SubStream(parentMemoryStream, 10, 4))
			{
				// do nothing for now
			}
			byte[] buffer = new byte[4];
			int read = subStream.Read(buffer, 0, 4);
		};

		// assert
		act.Should().Throw<ObjectDisposedException>().WithMessage("Cannot access a disposed object.\r\nObject name: 'SubStream'.");
	}

	private static MemoryStream CreateParentStream(int length)
	{
		byte[] data = new byte[length];
		for (int i = 0; i < length; i++)
			data[i] = (byte)(i % 251);
		return new MemoryStream(data);
	}

	[TestCase(1)]
	[TestCase(7)]
	[TestCase(4096)]
	[TestCase(100_000)]
	public async Task Ensure_ReadAsync_Memory_In_Chunks_Returns_Exactly_The_Sub_Range(int chunkSize)
	{
		await using MemoryStream parent = CreateParentStream(50_000);
		await using SubStream subStream = new(parent, 1234, 30_000);

		MemoryStream result = new();
		byte[] buffer = new byte[chunkSize];
		int read;
		while ((read = await subStream.ReadAsync(buffer.AsMemory())) > 0)
			result.Write(buffer, 0, read);

		result.ToArray().Should().Equal(parent.ToArray().Skip(1234).Take(30_000));
		subStream.Position.Should().Be(30_000);
	}

	[TestCase(3)]
	[TestCase(8192)]
	public void Ensure_Read_Span_In_Chunks_Returns_Exactly_The_Sub_Range(int chunkSize)
	{
		using MemoryStream parent = CreateParentStream(20_000);
		using SubStream subStream = new(parent, 500, 10_000);

		MemoryStream result = new();
		byte[] buffer = new byte[chunkSize];
		int read;
		while ((read = subStream.Read(buffer.AsSpan())) > 0)
			result.Write(buffer, 0, read);

		result.ToArray().Should().Equal(parent.ToArray().Skip(500).Take(10_000));
	}

	[Test]
	public async Task Ensure_Interleaved_SubStreams_On_Same_Parent_Read_Correct_Data()
	{
		await using MemoryStream parent = CreateParentStream(10_000);
		await using SubStream first = new(parent, 0, 5000);
		await using SubStream second = new(parent, 5000, 5000);

		MemoryStream firstResult = new();
		MemoryStream secondResult = new();
		byte[] buffer = new byte[333];
		int readFirst, readSecond;
		do
		{
			readFirst = await first.ReadAsync(buffer.AsMemory());
			firstResult.Write(buffer, 0, readFirst);
			readSecond = await second.ReadAsync(buffer, 0, buffer.Length);
			secondResult.Write(buffer, 0, readSecond);
		} while (readFirst > 0 || readSecond > 0);

		firstResult.ToArray().Should().Equal(parent.ToArray().Take(5000));
		secondResult.ToArray().Should().Equal(parent.ToArray().Skip(5000));
	}

	[Test]
	public async Task Ensure_SubStream_Can_Be_Decompressed_With_DeflateStream()
	{
		byte[] payload = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("FastPack SubStream test ", 10_000)));
		MemoryStream parent = new();
		parent.Write(new byte[100]); // prefix that must not be read
		await using (System.IO.Compression.DeflateStream deflate = new(parent, System.IO.Compression.CompressionLevel.Optimal, true))
			await deflate.WriteAsync(payload);
		long compressedLength = parent.Length - 100;
		parent.Write(new byte[100]); // suffix that must not be read
		parent.Position = 0;

		await using SubStream subStream = new(parent, 100, compressedLength);
		await using System.IO.Compression.DeflateStream decompress = new(subStream, System.IO.Compression.CompressionMode.Decompress);
		MemoryStream result = new();
		await decompress.CopyToAsync(result);

		result.ToArray().Should().Equal(payload);
	}

	[Test]
	public async Task Ensure_ReadAsync_On_Disposed_Stream_Throws()
	{
		await using MemoryStream parent = CreateParentStream(100);
		SubStream subStream = new(parent, 0, 10);
		await subStream.DisposeAsync();

		Func<Task<int>> act = async () => await subStream.ReadAsync(new byte[4].AsMemory());

		// the exact exception type is an implementation detail (NotSupportedException via CanRead or ObjectDisposedException)
		await act.Should().ThrowAsync<Exception>();
	}
}