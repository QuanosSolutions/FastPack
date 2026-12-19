using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace FastPack.Lib;

/// <summary>
/// Read-only stream over a region of a file. It reads with <see cref="RandomAccess"/> at absolute offsets, so many
/// instances can share one file handle and read from it in parallel.
/// </summary>
internal sealed class FileRegionStream : Stream
{
	private readonly SafeFileHandle _fileHandle;
	private readonly long _offset;
	private readonly long _length;
	private long _position;
	private bool _isDisposed;

	public FileRegionStream(SafeFileHandle fileHandle, long offset, long length)
	{
		ArgumentNullException.ThrowIfNull(fileHandle);
		ArgumentOutOfRangeException.ThrowIfNegative(offset);
		ArgumentOutOfRangeException.ThrowIfNegative(length);
		_fileHandle = fileHandle;
		_offset = offset;
		_length = length;
	}

	public override bool CanRead => !_isDisposed && !_fileHandle.IsClosed;
	public override bool CanSeek => !_isDisposed && !_fileHandle.IsClosed;
	public override bool CanWrite => false;
	public override long Length => _length;

	public override long Position
	{
		get => _position;
		set
		{
			ArgumentOutOfRangeException.ThrowIfNegative(value);
			_position = value;
		}
	}

	public override int Read(byte[] buffer, int offset, int count)
	{
		ValidateBufferArguments(buffer, offset, count);
		return Read(buffer.AsSpan(offset, count));
	}

	public override int Read(Span<byte> buffer)
	{
		int count = GetReadCount(buffer.Length);
		if (count == 0)
			return 0;

		int read = RandomAccess.Read(_fileHandle, buffer[..count], _offset + _position);
		_position += read;
		return read;
	}

	public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
	{
		ValidateBufferArguments(buffer, offset, count);
		return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
	}

	public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		int count = GetReadCount(buffer.Length);
		if (count == 0)
			return 0;

		int read = await RandomAccess.ReadAsync(_fileHandle, buffer[..count], _offset + _position, cancellationToken);
		_position += read;
		return read;
	}

	public override long Seek(long offset, SeekOrigin origin)
	{
		Position = origin switch {
			SeekOrigin.Begin => offset,
			SeekOrigin.Current => _position + offset,
			SeekOrigin.End => _length + offset,
			_ => throw new ArgumentOutOfRangeException(nameof(origin))
		};
		return _position;
	}

	public override void Flush()
	{
	}

	public override void SetLength(long value) => throw new NotSupportedException();
	public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

	protected override void Dispose(bool disposing)
	{
		// The handle is shared with other instances and owned by the caller, so it stays open.
		_isDisposed = true;
		base.Dispose(disposing);
	}

	private int GetReadCount(int requestedCount)
	{
		ObjectDisposedException.ThrowIf(_isDisposed || _fileHandle.IsClosed, this);
		return (int)Math.Clamp(_length - _position, 0, requestedCount);
	}
}