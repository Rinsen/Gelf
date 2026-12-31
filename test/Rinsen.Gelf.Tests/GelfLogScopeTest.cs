using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class GelfLogScopeTest
    {
        [Fact]
        public void WhenScopesArePushedAndDisposed_CurrentRestoresThePreviousScope()
        {
            Assert.Null(GelfLogScope.Current);

            var outer = GelfLogScope.Push("outer", new Dictionary<string, object> { { "key", "outer-value" } });
            Assert.NotNull(GelfLogScope.Current);
            Assert.Equal("outer-value", GetValue(GelfLogScope.Current!));

            var inner = GelfLogScope.Push("inner", new Dictionary<string, object> { { "key", "inner-value" } });
            Assert.Equal("inner-value", GetValue(GelfLogScope.Current!));

            inner.Dispose();
            Assert.Equal("outer-value", GetValue(GelfLogScope.Current!));

            outer.Dispose();
            Assert.Null(GelfLogScope.Current);
        }

        [Fact]
        public void WhenAScopeIsDisposedTwice_NothingChanges()
        {
            var scope = GelfLogScope.Push("only", new Dictionary<string, object> { { "key", "value" } });

            scope.Dispose();
            scope.Dispose();

            Assert.Null(GelfLogScope.Current);
        }

        [Fact]
        public async Task WhenScopesFlowAcrossAsyncContexts_TheyDoNotLeak()
        {
            var scope = GelfLogScope.Push("main", new Dictionary<string, object> { { "key", "main-value" } });

            await Task.Run(async () =>
            {
                // AsyncLocal flows into the task, so the scope is visible here.
                Assert.Equal("main-value", GetValue(GelfLogScope.Current!));
                await Task.CompletedTask;
            }, TestContext.Current.CancellationToken);

            // The background task must not have disturbed the caller's scope chain.
            Assert.Equal("main-value", GetValue(GelfLogScope.Current!));

            scope.Dispose();
            Assert.Null(GelfLogScope.Current);
        }

        private static string? GetValue(GelfLogScope scope)
        {
            foreach (var pair in scope.GetScopeKeyValuePairs())
            {
                if (pair.Key == "key")
                {
                    return pair.Value?.ToString();
                }
            }

            return null;
        }
    }
}