using System.Text.RegularExpressions;
using Xunit;

namespace Froglet.Registry.Tests;

public sealed class ValidationOutcomeTests
{
    [Fact]
    public void InterruptedValidationStopsBeforeWriteAndKeepsInputPrivate()
    {
        const string input = "fixture-input";
        int writes = 0;
        RegistryException failure = Assert.Throws<RegistryException>(() =>
        {
            RegistryService.ValidateBeforeWrite<int>(() => throw new RegexMatchTimeoutException(input, "fixture-rule", TimeSpan.FromSeconds(1)));
            writes++;
        });
        Assert.Equal(503, failure.Status);
        Assert.DoesNotContain(input, failure.Message);
        Assert.DoesNotContain("fixture-rule", failure.Message);
        Assert.Equal(0, writes);
    }

    [Fact]
    public void CompletedValidationIsEvaluatedOnceAndOrdinaryRefusalsArePreserved()
    {
        int calls = 0;
        Assert.Equal(1, RegistryService.ValidateBeforeWrite(() => ++calls));
        Assert.Equal(1, calls);
        var refusal = new RegistryException(400, "Invalid archive");
        Assert.Same(refusal, Assert.Throws<RegistryException>(() =>
            RegistryService.ValidateBeforeWrite<int>(() => throw refusal)));
    }
}
