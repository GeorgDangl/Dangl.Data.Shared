using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Dangl.Data.Shared.AspNetCore
{
    /// <summary>
    /// This middleware adds support for clients that send their request bodies compressed
    /// </summary>
    public class CompressedRequestMiddleware
    {
        private readonly RequestDelegate next;
        private const string ContentEncodingHeader = "Content-Encoding";
        private const string ContentEncodingGzip = "gzip";
        private const string ContentEncodingDeflate = "deflate";
        private const long DefaultMaxDecompressedBodySize = 30_000_000;

        /// <summary>
        /// This middleware adds support for clients that send their request bodies compressed
        /// </summary>
        public CompressedRequestMiddleware(RequestDelegate next)
        {
            this.next = next ?? throw new ArgumentNullException(nameof(next));
        }

        /// <summary>
        /// This middleware adds support for clients that send their request bodies compressed
        /// </summary>
        public async Task Invoke(HttpContext context)
        {
            var contentEncoding = context.Request.Headers[ContentEncodingHeader].ToString();
            var isGzip = string.Equals(contentEncoding, ContentEncodingGzip, StringComparison.OrdinalIgnoreCase);
            if (!isGzip && !string.Equals(contentEncoding, ContentEncodingDeflate, StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            var originalBody = context.Request.Body;
            using var body = new LimitedDecompressionStream(
                isGzip
                    ? (Stream)new GZipStream(originalBody, CompressionMode.Decompress, leaveOpen: true)
                    : new DeflateStream(originalBody, CompressionMode.Decompress, leaveOpen: true),
                () => context.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize
                    ?? DefaultMaxDecompressedBodySize);

            context.Request.Body = body;
            try
            {
                await next(context);
            }
            catch (BadHttpRequestException exception) when (ReferenceEquals(exception, body.Rejection) && !context.Response.HasStarted)
            {
                // Handle only errors raised by this decoder; server and application errors propagate.
            }
            finally
            {
                context.Request.Body = originalBody;
            }

            if (body.Rejection is { } rejection && !context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.StatusCode = rejection.StatusCode;
            }
        }
    }
}
