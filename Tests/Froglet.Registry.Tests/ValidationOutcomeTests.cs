using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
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

    [Fact]
    public async Task UnknownApiFailuresGiveOnlyACorrelationReference()
    {
        var context = new DefaultHttpContext { TraceIdentifier = "fixture-ref" };
        context.Request.Path = "/v1/packages";
        context.Request.QueryString = new QueryString("?name=fixture-query");
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        var logger = new RecordingLogger();
        await RegistryApp.UnexpectedApiFailure(context, logger, new InvalidOperationException("fixture-detail"));
        string body = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Contains("fixture-ref", body);
        Assert.Contains("fixture-ref", logger.Text);
        Assert.Contains(nameof(InvalidOperationException), logger.Text);
        Assert.DoesNotContain(nameof(InvalidOperationException), body);
        Assert.DoesNotContain("fixture-query", body + logger.Text);
        Assert.DoesNotContain("fixture-detail", body + logger.Text);
    }

    private sealed class RecordingLogger : ILogger
    {
        public string Text { get; private set; } = "";
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Text += formatter(state, exception) + exception;
    }
}
