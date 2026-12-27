using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace YouTube
{
    internal static class BoundedMediaResponse
    {
        internal static async Task<byte[]> ReadAsync(HttpResponseMessage response, long start, long end,
            int maxBytes, CancellationToken cancellationToken)
        {
            if (start < 0 || end < start || end - start >= maxBytes)
                throw new IOException("Media byte range exceeds the buffer budget");
            var size = (int)(end - start + 1);
            var range = response.Content.Headers.ContentRange;
            if ((range != null && (range.From != start || range.To != end))
                || (range == null && start > 0 && response.StatusCode != HttpStatusCode.PartialContent))
                throw new IOException("Media server ignored the requested byte range");
            var length = response.Content.Headers.ContentLength;
            if (length.HasValue && length.Value != size)
                throw new IOException("Unexpected media byte range length");

            var bytes = new byte[size];
            var received = 0;
            using (var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            {
                while (received < size)
                {
                    var read = await body.ReadAsync(bytes, received, size - received, cancellationToken).ConfigureAwait(false);
                    if (read == 0) throw new IOException("Incomplete media byte range");
                    received += read;
                }
            }
            return bytes;
        }
    }
}
