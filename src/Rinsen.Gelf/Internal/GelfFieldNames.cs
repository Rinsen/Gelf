using System.Text;

namespace Rinsen.Gelf.Internal
{
    /// <summary>
    /// Ensures GELF additional field names comply with the specification. The GELF spec requires additional
    /// field names to match <c>^[\w\.\-]*$</c> and to be prefixed with an underscore so the collector treats
    /// them as custom fields. Unvalidated, user supplied names (for example from a published API payload) could
    /// otherwise break ingestion or collide with reserved fields.
    /// </summary>
    internal static class GelfFieldNames
    {
        /// <summary>
        /// Returns a specification compliant field name for <paramref name="name"/>.
        /// </summary>
        /// <remarks>
        /// The returned name always starts with an underscore and contains only word characters, dots and dashes.
        /// Any disallowed character is replaced with an underscore. This never throws; a logging library must not
        /// take down the calling application.
        /// </remarks>
        public static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "_";
            }

            // Fast path: already compliant (underscore prefix, only allowed characters).
            if (IsCompliant(name))
            {
                return name;
            }

            var builder = new StringBuilder(name.Length + 1);

            // GELF treats an underscore prefix as the marker for additional fields.
            if (name[0] != '_')
            {
                builder.Append('_');
            }

            foreach (var c in name)
            {
                builder.Append(IsAllowed(c) ? c : '_');
            }

            return builder.ToString();
        }

        private static bool IsCompliant(string name)
        {
            if (name[0] != '_')
            {
                return false;
            }

            foreach (var c in name)
            {
                if (!IsAllowed(c))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAllowed(char c)
        {
            return c == '_' || c == '.' || c == '-' || char.IsLetterOrDigit(c);
        }
    }
}