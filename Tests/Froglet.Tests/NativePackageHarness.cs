using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A real HTTPS server on the loopback interface, for download tests that must never reach the internet: a
/// self-signed certificate for <c>localhost</c> and <c>127.0.0.1</c>, trusted only by <see cref="CreateHandler"/>.
/// Routes answer a body, a status, or a redirect; every request is counted.
/// </summary>
internal sealed class LocalHttpsServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 _certificate = CreateCertificate();
    private readonly Dictionary<string, Func<Response>> _routes = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _accepting;
    private int _requests;

    public LocalHttpsServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    /// <summary>How many requests reached the server.</summary>
    public int Requests => Volatile.Read(ref _requests);

    public List<string> Paths { get; } = [];

    public string Url(string path, string host = "localhost") => $"https://{host}:{Port}{path}";

    public void Serve(string path, byte[] body, bool chunked = false) =>
        _routes[path] = () => new Response(200, body, null, chunked);

    public void Redirect(string path, string location, int status = 302) =>
        _routes[path] = () => new Response(status, [], location, false);

    public void Fail(string path, int status) => _routes[path] = () => new Response(status, [], null, false);

    /// <summary>An HTTP handler that trusts this server's certificate and no other, and never redirects on its own.</summary>
    public HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && certificate.GetCertHashString() == _certificate.GetCertHashString()
        }
    };

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using SslStream ssl = new(client.GetStream(), leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate });
                string head = await ReadHeadAsync(ssl);
                string path = head.Split(' ', 3) is [_, var target, _] ? target : "/";
                Interlocked.Increment(ref _requests);
                lock (Paths)
                    Paths.Add(path);
                Response response = _routes.TryGetValue(path, out Func<Response>? route) ? route() : new Response(404, [], null, false);
                StringBuilder header = new();
                header.Append($"HTTP/1.1 {response.Status} {(response.Status == 200 ? "OK" : "Status")}\r\nConnection: close\r\n");
                if (response.Location is not null)
                    header.Append($"Location: {response.Location}\r\n");
                header.Append(response.Chunked ? "Transfer-Encoding: chunked\r\n" : $"Content-Length: {response.Body.Length}\r\n");
                header.Append("\r\n");
                await ssl.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()));
                if (response.Chunked)
                {
                    foreach (byte[] chunk in response.Body.Chunk(4096))
                    {
                        await ssl.WriteAsync(Encoding.ASCII.GetBytes($"{chunk.Length:X}\r\n"));
                        await ssl.WriteAsync(chunk);
                        await ssl.WriteAsync("\r\n"u8.ToArray());
                    }
                    await ssl.WriteAsync("0\r\n\r\n"u8.ToArray());
                }
                else
                {
                    await ssl.WriteAsync(response.Body);
                }
                await ssl.FlushAsync();
            }
            catch (Exception exception) when (exception is IOException or SocketException or System.Security.Authentication.AuthenticationException)
            {
                // A client that hung up (a size limit hit mid-body) is not a server failure.
            }
        }
    }

    private static async Task<string> ReadHeadAsync(Stream stream)
    {
        List<byte> bytes = [];
        byte[] one = new byte[1];
        while (bytes.Count < 16384 && await stream.ReadAsync(one) == 1)
        {
            bytes.Add(one[0]);
            if (bytes.Count >= 4 && bytes[^1] == '\n' && bytes[^2] == '\r' && bytes[^3] == '\n' && bytes[^4] == '\r')
                break;
        }
        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static X509Certificate2 CreateCertificate()
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder names = new();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using X509Certificate2 created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // An ephemeral key cannot serve TLS on every platform: a PFX round trip gives the certificate a usable one.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        try
        {
            await _accepting;
        }
        catch (OperationCanceledException)
        {
        }
        _certificate.Dispose();
        _stop.Dispose();
    }

    private sealed record Response(int Status, byte[] Body, string? Location, bool Chunked);
}

/// <summary>
/// Runs one function of a compiled program on the three tiers — the VM, the typed IL tier and a native binary built
/// from the C backend under ASan and UBSan — and answers <c>ok &lt;value&gt;</c> or <c>error &lt;code&gt;</c>, so a test
/// compares them directly.
/// </summary>
internal static class ThreeTiers
{
    public static FletHost Host(IEnumerable<(string Name, string Path)> libraries) => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AllowNativeLibraries(options =>
        {
            foreach ((string name, string path) in libraries)
                options.Map(name, path);
        })
        .Build();

    public static BytecodeModule Compile(string entry, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    public static string Vm(BytecodeModule module, FletHost host, string function, long argument)
    {
        using FletVirtualMachine machine = new(module, host);
        FletExecutionResult initialization = machine.Execute();
        if (!initialization.IsSuccess)
            return $"error {initialization.Error?.Code}";
        FletExecutionResult call = machine.InvokeFunction(function, [FletValue.FromInteger(argument)]);
        return call.IsSuccess ? $"ok {call.Value.AsInteger()}" : $"error {call.Error?.Code}";
    }

    public static string Il(BytecodeModule module, FletHost host, string function, long argument)
    {
        FletIlCompilationResult compiled = new FletIlCompiler(module, host).CompileFunction(function);
        Assert.True(compiled.IsSuccess, compiled.FailureReason);
        try
        {
            return $"ok {(long)compiled.Function!.Invoke(argument)!}";
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return $"error {IlDynamicOperations.GetExceptionValue(exception.InnerException).AsError().Code}";
        }
    }

    /// <summary>The native answer, or null when the machine has no C compiler.</summary>
    public static string? Native(BytecodeModule module, FletHost host, string function, long argument)
    {
        string? compiler = FindCompiler();
        if (compiler is null)
            return null;
        FletCCompilationResult emitted = new FletCCompiler(module, host).CompileFunction(function);
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string work = Directory.CreateTempSubdirectory("frog-foreign-c").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    if (status.code != NULL) {
                        printf("error %s", status.code);
                        return 0;
                    }
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    printf("ok %lld", (long long)result);
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "kernel");
            List<string> arguments =
            [
                "-std=c11", "-Wall", "-Wextra", "-O1", "-g", .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined), "-DFROGLET_TRACK_ALLOCATIONS",
                "-I", work, Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                "-o", binary
            ];
            IReadOnlyList<string> link = host.NativeLibraries!.GetLinkerArguments(emitted.NativeLibraries);
            arguments.AddRange(link);
            foreach (string folder in link.Where(File.Exists).Select(path => Path.GetDirectoryName(path)!).Distinct())
                arguments.Add("-Wl,-rpath," + folder);
            arguments.Add("-lm");
            (int exit, _, string error) = Execute(compiler, arguments, work);
            Assert.True(exit == 0, $"The emitted C did not build:{Environment.NewLine}{error}");
            (int runExit, string output, string runError) = Execute(binary, [argument.ToString()], work);
            Assert.True(runExit == 0, $"The native binary failed:{Environment.NewLine}{runError}");
            return output.Trim();
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>The same answer on all three tiers (the native one when there is a C compiler), returned.</summary>
    public static string Agree(BytecodeModule module, FletHost host, string function, long argument)
    {
        string vm = Vm(module, host, function, argument);
        Assert.Equal(vm, Il(module, host, function, argument));
        if (Native(module, host, function, argument) is { } native)
            Assert.Equal(vm, native);
        return vm;
    }

    public static string? FindCompiler()
    {
        foreach (string candidate in (string[])["clang", "gcc", "cc"])
        {
            try
            {
                if (Execute(candidate, ["--version"], Path.GetTempPath()).ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
            }
        }
        return null;
    }

    public static bool HasTool(string name)
    {
        try
        {
            return Execute(name, ["--version"], Path.GetTempPath()).ExitCode == 0;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public static (int ExitCode, string Output, string Error) Execute(string file, IEnumerable<string> arguments, string directory)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in Froglet.Tiering.FletMsvcEnvironment.ArgumentsFor(file, arguments))
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw new InvalidOperationException($"'{file}' could not start.");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error.Result);
    }
}
