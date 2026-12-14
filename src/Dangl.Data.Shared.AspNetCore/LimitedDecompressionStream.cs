using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace Dangl.Data.Shared.AspNetCore
{
    internal sealed class LimitedDecompressionStream : Stream
    {
        private readonly Stream decompressor;
        private readonly Func<long> getLimit;
        private long? remaining;

        public LimitedDecompressionStream(Stream decompressor, Func<long> getLimit)
        {
            this.decompressor = decompressor;
            this.getLimit = getLimit;
        }

        public BadHttpRequestException Rejection { get; private set; }
        public override bool CanRead => decompressor.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            var count = GetReadSize(buffer.Length);
            try
            {
                return CountBytes(decompressor.Read(buffer.Slice(0, count)));
            }
            catch (InvalidDataException exception)
            {
                throw RejectInvalidBody(exception);
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = GetReadSize(buffer.Length);
            try
            {
                return CountBytes(await decompressor.ReadAsync(buffer.Slice(0, count), cancellationToken));
            }
            catch (InvalidDataException exception)
            {
                throw RejectInvalidBody(exception);
            }
        }

        private int GetReadSize(int requested)
        {
            if (Rejection != null)
            {
                throw Rejection;
            }

            // Read the limit lazily so middleware and MVC filters can set the request-size feature first.
            remaining ??= getLimit();

            // Read at most one extra byte to distinguish an exact-limit body from an oversized one.
            return requested <= remaining.Value ? requested : (int)remaining.Value + 1;
        }

        private int CountBytes(int count)
        {
            if (count > remaining.Value)
            {
                throw Rejection = new BadHttpRequestException("The decompressed request body is too large.",
                    StatusCodes.Status413PayloadTooLarge);
            }

            remaining -= count;
            return count;
        }

        private BadHttpRequestException RejectInvalidBody(InvalidDataException exception)
        {
            return Rejection = new BadHttpRequestException("The compressed request body is invalid.",
                StatusCodes.Status400BadRequest, exception);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                decompressor.Dispose();
            }

            base.Dispose(disposing);
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}