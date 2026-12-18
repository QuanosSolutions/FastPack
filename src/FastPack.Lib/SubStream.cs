using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FastPack.Lib;

internal class SubStream : Stream
{
	private long StartPositionInParentStream { get; }
	private long PositionInParentStream { get; set; }
	private long EndPositionInParentStream { get; }
	private Stream ParentStream { get; }
	private bool IsDisposed { get; set; }

	public SubStream(Stream parentStream, long startPosition, long maxLength)
	{
		StartPositionInParentStream = startPosition;
		PositionInParentStream = startPosition;
		EndPositionInParentStream = startPosition + maxLength;
		ParentStream = parentStream;
	}

	public override long Length
	{
		get
		{
			ThrowIfDisposed();
			return EndPositionInParentStream - StartPositionInParentStream;
		}
	}

	public override long Position {
		get
		{
			ThrowIfDisposed();
			return PositionInParentStream - StartPositionInParentStream;
		}
		set
		{
			throw new NotSupportedException("Seeking is not supported!");
		}
	}

	public override bool CanRead => ParentStream.CanRead && !IsDisposed;

	public override bool CanSeek => false;

	public override bool CanWrite => false;

	private void ThrowIfDisposed()
	{
		if (IsDisposed)
			throw new ObjectDisposedException(GetType().Name);
	}

	private void ThrowIfCantRead()
	{
		if (!CanRead)
			throw new NotSupportedException("Can not read!");
	}

	public override int Read(byte[] buffer, int offset, int count)
	{
		ValidateBufferArguments(buffer, offset, count);
		return Read(buffer.AsSpan(offset, count));
	}

	public override int Read(Span<byte> buffer)
	{
		int count = PrepareRead(buffer.Length);
		if (count == 0)
			return 0;

		int readBytes = ParentStream.Read(buffer[..count]);
		PositionInParentStream += readBytes;
		return readBytes;
	}

	public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
	{
		ValidateBufferArguments(buffer, offset, count);
		return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
	}

	// Without this override the Stream base implementation is used, which runs the synchronous Read on the
	// thread pool (serialized by a semaphore) for every read of the DeflateStream instead of reading asynchronously.
	public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		int count = PrepareRead(buffer.Length);
		if (count == 0)
			return 0;

		int readBytes = await ParentStream.ReadAsync(buffer[..count], cancellationToken).ConfigureAwait(false);
		PositionInParentStream += readBytes;
		return readBytes;
	}

	/// <summary>
	/// Validates the state, positions the parent stream and returns the number of bytes that may be read.
	/// </summary>
	private int PrepareRead(int requestedCount)
	{
		ThrowIfDisposed();
		ThrowIfCantRead();

		if (ParentStream.Position != PositionInParentStream)
			ParentStream.Seek(PositionInParentStream, SeekOrigin.Begin);

		return (int)Math.Min(requestedCount, EndPositionInParentStream - PositionInParentStream);
	}

	public override long Seek(long offset, SeekOrigin origin)
	{
		ThrowIfDisposed();
		throw new NotSupportedException("Seeking is not supported.");
	}

	public override void SetLength(long value)
	{
		ThrowIfDisposed();
		throw new NotSupportedException("SetLength requires seeking and writing, which is not supported.");
	}

	public override void Write(byte[] buffer, int offset, int count)
	{
		ThrowIfDisposed();
		throw new NotSupportedException("Writing is not supported.");
	}

	public override void Flush()
	{
		ThrowIfDisposed();
		throw new NotSupportedException("Writing is not supported.");
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing && !IsDisposed)
			IsDisposed = true;

		base.Dispose(disposing);
	}
}