namespace Transformations
{
    using System;
    using System.Runtime.InteropServices;
    using System.Text;

    /// <summary>
    /// URL and file-path utility extensions.
    /// </summary>
    public static class WebAndFileExtensions
    {
        /// <summary>
        /// Appends URL segments using exactly one forward slash between components.
        /// </summary>
        /// <param name="baseUri">Base URI string.</param>
        /// <param name="segments">Unescaped URL path segments to append. Dot components are rejected.</param>
        /// <returns>Combined URI string.</returns>
        public static string AppendUrlSegment(this string baseUri, params string[] segments)
        {
            if (string.IsNullOrEmpty(baseUri))
            {
                return baseUri;
            }

            if (segments == null || segments.Length == 0)
            {
                return baseUri;
            }

            // Preserve the original query and fragment while extending the path.
            int suffixStart = baseUri.IndexOfAny(new[] { '?', '#' });
            string suffix = suffixStart < 0 ? string.Empty : baseUri[suffixStart..];
            string path = suffixStart < 0 ? baseUri : baseUri[..suffixStart];
            string normalizedBase = path.Replace('\\', '/').TrimEnd('/');
            var sb = new StringBuilder(normalizedBase);

            foreach (string segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment))
                {
                    continue;
                }

                string cleanSegment = segment.Replace('\\', '/').Trim('/');
                if (cleanSegment.Length == 0)
                {
                    continue;
                }

                if (sb.Length == 0 || sb[sb.Length - 1] != '/')
                {
                    sb.Append('/');
                }

                // Reject dot components before escaping, including in slash-separated input.
                string[] components = cleanSegment.Split('/');
                if (Array.Exists(components, component => component is "." or ".."))
                    throw new ArgumentException("URL segments cannot contain dot path components.", nameof(segments));
                sb.Append(string.Join("/", Array.ConvertAll(components, Uri.EscapeDataString)));
            }

            return sb.Append(suffix).ToString();
        }

        /// <summary>
        /// Converts path separators to the current OS native style.
        /// </summary>
        /// <param name="path">Input path.</param>
        /// <returns>Path using current OS separator style.</returns>
        public static string ToLocalPath(this string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }

            bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            return isWindows
                ? path.Replace('/', '\\')
                : path.Replace('\\', '/');
        }
    }
}
