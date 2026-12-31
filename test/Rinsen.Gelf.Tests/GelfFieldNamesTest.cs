using System.Collections.Generic;
using Rinsen.Gelf.Internal;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class GelfFieldNamesTest
    {
        [Theory]
        [InlineData("_already_compliant", "_already_compliant")]
        [InlineData("_with.dots-and-dashes", "_with.dots-and-dashes")]
        [InlineData("noPrefix", "_noPrefix")]
        [InlineData("bad key!", "_bad_key_")]
        [InlineData("", "_")]
        public void WhenSanitizing_TheResultIsGelfCompliant(string input, string expected)
        {
            Assert.Equal(expected, GelfFieldNames.Sanitize(input));
        }

        [Fact]
        public void WhenSanitizing_CompliantNamesAreReturnedUnchanged()
        {
            const string compliant = "_unchanged";

            // Fast path returns the same instance, avoiding allocations on the hot logging path.
            Assert.Same(compliant, GelfFieldNames.Sanitize(compliant));
        }
    }
}