using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FastPack.Lib.Hashing;
using AwesomeAssertions;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib.Hashing;

[TestFixture]
public class XXHashProviderTests
{
	[Test]
	public void Ensure_GetHashSizeInBytes_Works()
	{
		// arrange
		IHashProvider hashProvider = new XXHashProvider();

		// act
		int hashSizeInBytes = hashProvider.GetHashSizeInBytes();

		// assert
		hashSizeInBytes.Should().Be(8);
	}

	[Test]
	public void Ensure_HashStringToBytes_Works()
	{
		// arrange
		IHashProvider hashProvider = new XXHashProvider();
		string test = "12345678";

		// act
		byte[] bytes = hashProvider.HashStringToBytes(test);

		// assert
		bytes.Length.Should().Be(8);
		bytes[0].Should().Be(0x4E);
		bytes[1].Should().Be(0x61);
		bytes[2].Should().Be(0xBC);
		bytes[3].Should().Be(0x00);
		bytes[4].Should().Be(0x00);
		bytes[5].Should().Be(0x00);
		bytes[6].Should().Be(0x00);
		bytes[7].Should().Be(0x00);
	}

	[Test]
	public void Ensure_HashBytesToString_Works()
	{
		// arrange
		IHashProvider hashProvider = new XXHashProvider();
		byte[] bytes = {
			0x4E,
			0x61,
			0xBC,
			0x00,
			0x00,
			0x00,
			0x00,
			0x00,
		};

		// act
		string value = hashProvider.HashBytesToString(bytes);

		// assert
		value.Should().Be("12345678");
	}

	[Test]
	public async Task Ensure_CalculateHash_Works()
	{
		// arrange
		IHashProvider hashProvider = new XXHashProvider();
		byte[] someData = System.Text.Encoding.UTF8.GetBytes("testData");
		await using MemoryStream memoryStream = new MemoryStream();
		memoryStream.Write(someData, 0, someData.Length);
		memoryStream.Position = 0;

		// act
		string value = await hashProvider.CalculateHash(memoryStream);

		// assert
		value.Should().Be("11372068393339243384");
	}

	private static IEnumerable<int> GetLengths()
	{
		// every length up to a few XXH64 stripes, then lengths around the block size of the hash provider
		for (int length = 0; length <= 300; length++)
			yield return length;
		foreach (int length in new[] { 1023, 1024, 1025, 65535, 65536, 65537, 512 * 1024 - 1, 512 * 1024, 512 * 1024 + 1, 1024 * 1024 + 3, 5 * 1024 * 1024 + 17 })
			yield return length;
	}

	[TestCaseSource(nameof(GetLengths))]
	public async Task Ensure_CalculateHash_Returns_The_Same_Hashes_As_Standart_Hash_xxHash(int length)
	{
		// arrange
		IHashProvider hashProvider = new XXHashProvider();
		byte[] data = CreateRandomData(length);

		// act
		string hash = await hashProvider.CalculateHash(new MemoryStream(data));

		// assert
		ulong expectedHash = await Standart.Hash.xxHash.xxHash64.ComputeHashAsync(new MemoryStream(data), 512 * 1024); // the call of the hash provider before
		hash.Should().Be(expectedHash.ToString());
	}

	[TestCase(1, 0)]
	[TestCase(1, 1)]
	[TestCase(1, 4096)]
	[TestCase(1, 512 * 1024 + 1)]
	[TestCase(7919, 512 * 1024 * 3 + 5)]
	public async Task Ensure_CalculateHash_Reads_Until_The_End_Of_A_Stream_With_Partial_Reads(int maxBytesPerRead, int length)
	{
		// arrange
		IHashProvider hashProvider = new XXHashProvider();
		byte[] data = CreateRandomData(length);

		// act
		string hash = await hashProvider.CalculateHash(new PartialReadStream(new MemoryStream(data), maxBytesPerRead));

		// assert
		ulong expectedHash = await Standart.Hash.xxHash.xxHash64.ComputeHashAsync(new MemoryStream(data), 512 * 1024); // the call of the hash provider before
		hash.Should().Be(expectedHash.ToString());
	}

	private static byte[] CreateRandomData(int length)
	{
		byte[] data = new byte[length];
		new Random(length).NextBytes(data);
		return data;
	}

	// Non-seekable stream that returns between 1 and maxBytesPerRead bytes per read, like network or pipe streams may do.
	private sealed class PartialReadStream(Stream inner, int maxBytesPerRead) : Stream
	{
		private readonly Random _random = new(42);

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, _random.Next(1, maxBytesPerRead + 1)));
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}
}