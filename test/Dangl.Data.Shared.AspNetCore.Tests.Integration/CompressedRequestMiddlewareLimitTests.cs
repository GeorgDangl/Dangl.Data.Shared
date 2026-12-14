using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Xunit;

namespace Dangl.Data.Shared.AspNetCore.Tests.Integration
{
    public class CompressedRequestMiddlewareLimitTests
    {
        private const int Limit = 64;

        [Theory]
        [InlineData("gzip", Limit, StatusCodes.Status200OK)]
        [InlineData("gzip", Limit + 1, StatusCodes.Status413PayloadTooLarge)]
        [InlineData("deflate", Limit, StatusCodes.Status200OK)]
        [InlineData("deflate", Limit + 1, StatusCodes.Status413PayloadTooLarge)]
        public async Task EnforcesLimitAcrossSynchronousAndAsynchronousReads(string encoding, int length, int statusCode)
        {
            using var originalBody = Compress(encoding, length);
            var context = new DefaultHttpContext();
            context.Request.Body = originalBody;
            context.Request.Headers.ContentEncoding = encoding;
            Stream decodedBody = null;
            var bytesRead = 0;

            var middleware = new CompressedRequestMiddleware(async requestContext =>
            {
                requestContext.Features.Set<IHttpMaxRequestBodySizeFeature>(new RequestSizeLimit { MaxRequestBodySize = Limit });
                decodedBody = requestContext.Request.Body;
                var buffer = new byte[16];
                bytesRead += decodedBody.Read(buffer, 0, buffer.Length);
                int count;
                while ((count = await decodedBody.ReadAsync(buffer.AsMemory())) != 0)
                {
                    bytesRead += count;
                }
            });

            await middleware.Invoke(context);

            Assert.Equal(statusCode, context.Response.StatusCode);
            Assert.InRange(bytesRead, 1, Limit);
            if (statusCode == StatusCodes.Status200OK)
            {
                Assert.Equal(length, bytesRead);
            }
            Assert.Same(originalBody, context.Request.Body);
            Assert.True(originalBody.CanRead);
            Assert.False(decodedBody.CanRead);
        }

        [Theory]
        [InlineData("gzip")]
        [InlineData("deflate")]
        public async Task ReturnsBadRequestForInvalidCompressedBody(string encoding)
        {
            using var originalBody = new MemoryStream(new byte[] { 0x07, 0, 0, 0 });
            var context = new DefaultHttpContext();
            context.Request.Body = originalBody;
            context.Request.Headers.ContentEncoding = encoding;
            var middleware = new CompressedRequestMiddleware(requestContext =>
                requestContext.Request.Body.CopyToAsync(Stream.Null));

            await middleware.Invoke(context);

            Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
            Assert.Same(originalBody, context.Request.Body);
            Assert.True(originalBody.CanRead);
        }

        [Fact]
        public async Task DoesNotHandleApplicationInvalidDataExceptions()
        {
            using var originalBody = new MemoryStream();
            var context = new DefaultHttpContext();
            context.Request.Body = originalBody;
            context.Request.Headers.ContentEncoding = "gzip";
            var middleware = new CompressedRequestMiddleware(_ => throw new InvalidDataException());

            await Assert.ThrowsAsync<InvalidDataException>(() => middleware.Invoke(context));

            Assert.Same(originalBody, context.Request.Body);
        }

        private static MemoryStream Compress(string encoding, int length)
        {
            var stream = new MemoryStream();
            using (var compressor = encoding == "gzip"
                ? (Stream)new GZipStream(stream, CompressionMode.Compress, leaveOpen: true)
                : new DeflateStream(stream, CompressionMode.Compress, leaveOpen: true))
            {
                compressor.Write(new byte[length]);
            }
            stream.Position = 0;
            return stream;
        }

        private sealed class RequestSizeLimit : IHttpMaxRequestBodySizeFeature
        {
            public bool IsReadOnly => false;
            public long? MaxRequestBodySize { get; set; }
        }
    }
}