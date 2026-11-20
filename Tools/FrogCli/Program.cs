using System.Text;
using Froglet.Cli;
using Froglet.Packages;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

CliArguments parsed;
try
{
    parsed = CliArguments.Parse(args);
}
catch (CliUsageException exception)
{
    Terminal plain = Terminal.Detect(forcePlain: true);
    plain.Error("frog : " + exception.Message);
    plain.Error("Aide : frog help");
    return Cli.UsageExitCode;
}

Terminal terminal = Terminal.Detect(parsed.Flag("plain") || parsed.Flag("no-color"));
Cli cli = new(terminal, parsed);
try
{
    return await cli.RunAsync();
}
catch (CliUsageException exception)
{
    cli.Fail("Commande incomplète", exception.Message, "Aide : frog help " + (parsed.Command ?? ""));
    return Cli.UsageExitCode;
}
catch (FrogPackageException exception)
{
    cli.Fail(exception is FrogResolutionException ? "Impossible de résoudre les dépendances" : "Échec",
        exception.Message, exception.Hint);
    return Cli.FailureExitCode;
}
catch (OperationCanceledException)
{
    cli.Fail("Interrompu", null, null);
    return Cli.FailureExitCode;
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    cli.Fail("Erreur d'accès aux fichiers", exception.Message, null);
    return Cli.FailureExitCode;
}
