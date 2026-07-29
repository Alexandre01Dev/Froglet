using System.Text.Json;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>Increment 1: the handshake, the announced capabilities, and a clean exit.</summary>
public sealed class LifecycleTests
{
    [Fact]
    public async Task Initialize_reports_the_server_identity()
    {
        await using LspTestClient client = LspTestClient.Start();

        await client.InitializeAsync(RepositoryLayout.Root);

        JsonElement serverInfo = client.InitializeResult.GetProperty("serverInfo");
        Assert.Equal("froglet-lsp", serverInfo.GetProperty("name").GetString());
        Assert.False(string.IsNullOrWhiteSpace(serverInfo.GetProperty("version").GetString()));
    }

    [Fact]
    public async Task Initialize_answers_before_any_other_traffic()
    {
        await using LspTestClient client = LspTestClient.Start();

        JsonElement capabilities = await client.InitializeAsync(RepositoryLayout.Root);

        // The handshake must produce a capabilities object even before any feature exists,
        // otherwise clients refuse the connection outright.
        Assert.Equal(JsonValueKind.Object, capabilities.ValueKind);
    }

    [Fact]
    public async Task Shutdown_then_exit_ends_the_process_with_code_zero()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        int exitCode = await client.ShutdownAsync();

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task Standard_output_carries_protocol_only_and_logs_go_to_standard_error()
    {
        await using LspTestClient client = LspTestClient.Start("--log-level", "trace");

        await client.InitializeAsync(RepositoryLayout.Root);

        // If a log record had leaked onto stdout, the framed read above would already have
        // thrown. What is left to check is that logging happened at all, on the right channel.
        Assert.Contains("froglet-lsp", client.StandardError);
    }

    [Fact]
    public async Task Log_file_option_records_the_session()
    {
        string logFile = Path.Combine(Path.GetTempPath(), $"froglet-lsp-{Guid.NewGuid():N}.log");

        try
        {
            await using (LspTestClient client = LspTestClient.Start("--log-level", "debug", "--log-file", logFile))
            {
                await client.InitializeAsync(RepositoryLayout.Root);
                await client.ShutdownAsync();
            }

            Assert.True(File.Exists(logFile));
            string contents = await File.ReadAllTextAsync(logFile);
            Assert.Contains("initialize", contents);
        }
        finally
        {
            if (File.Exists(logFile))
                File.Delete(logFile);
        }
    }
}
