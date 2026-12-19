using System;
using System.IO;
using System.Threading.Tasks;
using FastPack.Lib;
using FastPack.TestFramework.Common;
using AwesomeAssertions;
using Microsoft.Win32.SafeHandles;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
internal class FileRegionStreamTests
{
	private static byte[] CreateContent(int length)
	{
		byte[] content = new byte[length];
		for (int i = 0; i < length; i++)
			content[i] = (byte)(i % 251);
		return content;
	}

	[TestCase(1, 0)]
	[TestCase(7, 0)]
	[TestCase(4096, 0)]
	[TestCase(1, 64)]
	[TestCase(7, 64)]
	[TestCase(4096, 64)]
	[TestCase(7, 5000)]
	[TestCase(4096, 1024 * 1024)]
	[TestCase(8192, 1024 * 1024)]
	public async Task Ensure_Reads_Return_Exactly_The_Region(int chunkSize, int bufferSize)
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string path = Path.Combine(testContext.TestRootDirectoryPath, "data.bin");
		byte[] content = CreateContent(10_000);
		await File.WriteAllBytesAsync(path, content);
		using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);

		await using FileRegionStream syncStream = new(handle, 1234, 5000, bufferSize);
		await using FileRegionStream asyncStream = new(handle, 1234, 5000, bufferSize);
		MemoryStream syncResult = new();
		MemoryStream asyncResult = new();
		byte[] buffer = new byte[chunkSize];
		int read;
		while ((read = syncStream.Read(buffer, 0, buffer.Length)) > 0)
			syncResult.Write(buffer, 0, read);
		while ((read = await asyncStream.ReadAsync(buffer.AsMemory())) > 0)
			asyncResult.Write(buffer, 0, read);

		syncResult.ToArray().Should().Equal(content.AsSpan(1234, 5000).ToArray());
		asyncResult.ToArray().Should().Equal(content.AsSpan(1234, 5000).ToArray());
		syncStream.Position.Should().Be(5000);
		syncStream.Length.Should().Be(5000);
	}

	[Test]
	public async Task Ensure_Seek_Moves_Within_The_Region()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string path = Path.Combine(testContext.TestRootDirectoryPath, "data.bin");
		byte[] content = CreateContent(1000);
		await File.WriteAllBytesAsync(path, content);
		using SafeFileHandle handle = File.OpenHandle(path);

		await using FileRegionStream stream = new(handle, 100, 200);
		stream.Seek(-10, SeekOrigin.End).Should().Be(190);
		byte[] buffer = new byte[50];

		stream.Read(buffer, 0, buffer.Length).Should().Be(10);
		buffer.AsSpan(0, 10).ToArray().Should().Equal(content.AsSpan(290, 10).ToArray());
		stream.Read(buffer, 0, buffer.Length).Should().Be(0);
	}

	[Test]
	public async Task Ensure_Buffered_Reads_Follow_Seeks()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string path = Path.Combine(testContext.TestRootDirectoryPath, "data.bin");
		byte[] content = CreateContent(1000);
		await File.WriteAllBytesAsync(path, content);
		using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);

		await using FileRegionStream stream = new(handle, 100, 800, 64);
		byte[] buffer = new byte[10];

		// read inside the buffer, seek back into it, then seek far behind it
		(await stream.ReadAsync(buffer.AsMemory())).Should().Be(10);
		buffer.Should().Equal(content.AsSpan(100, 10).ToArray());
		stream.Seek(5, SeekOrigin.Begin);
		stream.Read(buffer, 0, buffer.Length).Should().Be(10);
		buffer.Should().Equal(content.AsSpan(105, 10).ToArray());
		stream.Seek(700, SeekOrigin.Begin);
		(await stream.ReadAsync(buffer.AsMemory())).Should().Be(10);
		buffer.Should().Equal(content.AsSpan(800, 10).ToArray());
		stream.Seek(60, SeekOrigin.Begin);
		stream.Read(buffer, 0, buffer.Length).Should().Be(10);
		buffer.Should().Equal(content.AsSpan(160, 10).ToArray());
		stream.Seek(-5, SeekOrigin.End);
		(await stream.ReadAsync(buffer.AsMemory())).Should().Be(5);
		buffer.AsSpan(0, 5).ToArray().Should().Equal(content.AsSpan(895, 5).ToArray());
		stream.Position.Should().Be(800);
	}

	[Test]
	public void Ensure_Read_After_Closing_The_Handle_Throws()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string path = Path.Combine(testContext.TestRootDirectoryPath, "data.bin");
		File.WriteAllBytes(path, CreateContent(100));
		SafeFileHandle handle = File.OpenHandle(path);
		FileRegionStream stream = new(handle, 0, 100);
		handle.Dispose();

		Action act = () => stream.ReadByte();

		act.Should().Throw<ObjectDisposedException>();
	}

	[Test]
	public void Ensure_Read_After_Dispose_Throws_And_Keeps_The_Handle_Open()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string path = Path.Combine(testContext.TestRootDirectoryPath, "data.bin");
		File.WriteAllBytes(path, CreateContent(100));
		using SafeFileHandle handle = File.OpenHandle(path);
		FileRegionStream stream = new(handle, 0, 100, 64);
		stream.ReadByte().Should().Be(0);
		stream.Dispose();

		Action act = () => stream.ReadByte();

		act.Should().Throw<ObjectDisposedException>();
		stream.CanRead.Should().BeFalse();
		stream.CanSeek.Should().BeFalse();
		handle.IsClosed.Should().BeFalse();
	}
}