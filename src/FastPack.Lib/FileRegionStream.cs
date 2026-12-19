using System;
using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace FastPack.Lib;

/// <summary>
/// Read-only stream over a region of a file. It reads with <see cref="RandomAccess"/> at absolute offsets, so many
/// instances can share one file handle and read from it in parallel.
/// With a buffer size, reads smaller than the buffer are served from a buffer rented from <see cref="ArrayPool{T}.Shared"/>.
/// The buffer is returned when the stream is disposed.
/// </summary>
internal sealed class FileRegionStream : Stream
{
	private readonly SafeFileHandle _fileHandle;
	private readonly long _offset;
	private readonly long _length;
	private readonly int _bufferSize;
	private byte[] _buffer;
	private long _bufferPosition;
	private int _bufferCount;
	private long _position;
	private bool _isDisposed;

	public FileRegionStream(SafeFileHandle fileHandle, long offset, long length, int bufferSize = 0)
	{
		ArgumentNullException.ThrowIfNull(fileHandle);
		ArgumentOutOfRangeException.ThrowIfNegative(offset);
		ArgumentOutOfRangeException.ThrowIfNegative(length);
		ArgumentOutOfRangeException.ThrowIfNegative(bufferSize);
		_fileHandle = fileHandle;
		_offset = offset;
		_length = length;
		_bufferSize = bufferSize;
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

		if (TryReadFromBuffer(buffer[..count], out int read))
			return read;

		if (!ShouldFillBuffer(count))
		{
			read = RandomAccess.Read(_fileHandle, buffer[..count], _offset + _position);
			_position += read;
			return read;
		}

		_bufferCount = RandomAccess.Read(_fileHandle, RentBuffer().Span, _offset + _bufferPosition);
		TryReadFromBuffer(buffer[..count], out read);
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

		if (TryReadFromBuffer(buffer.Span[..count], out int read))
			return read;

		if (!ShouldFillBuffer(count))
		{
			read = await RandomAccess.ReadAsync(_fileHandle, buffer[..count], _offset + _position, cancellationToken);
			_position += read;
			return read;
		}

		_bufferCount = await RandomAccess.ReadAsync(_fileHandle, RentBuffer(), _offset + _bufferPosition, cancellationToken);
		TryReadFromBuffer(buffer.Span[..count], out read);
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
		if (_buffer != null)
		{
			ArrayPool<byte>.Shared.Return(_buffer);
			_buffer = null;
			_bufferCount = 0;
		}
		base.Dispose(disposing);
	}

	private bool TryReadFromBuffer(Span<byte> destination, out int read)
	{
		long bufferOffset = _position - _bufferPosition;
		if (_bufferCount == 0 || bufferOffset < 0 || bufferOffset >= _bufferCount)
		{
			read = 0;
			return false;
		}

		read = Math.Min(destination.Length, _bufferCount - (int)bufferOffset);
		_buffer.AsSpan((int)bufferOffset, read).CopyTo(destination);
		_position += read;
		return true;
	}

	// A read that reaches the end of the region gains nothing from the buffer and would only copy the data once more.
	private bool ShouldFillBuffer(int count) => count < _bufferSize && count < _length - _position;

	/// <summary>Rents the buffer if needed and moves it to the current position. Returns the part of the buffer to fill.</summary>
	private Memory<byte> RentBuffer()
	{
		_buffer ??= ArrayPool<byte>.Shared.Rent(_bufferSize);
		_bufferPosition = _position;
		_bufferCount = 0;
		return _buffer.AsMemory(0, (int)Math.Min(_bufferSize, _length - _position));
	}

	private int GetReadCount(int requestedCount)
	{
		ObjectDisposedException.ThrowIf(_isDisposed || _fileHandle.IsClosed, this);
		return (int)Math.Clamp(_length - _position, 0, requestedCount);
	}
}