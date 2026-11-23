using NootBook.Cli.Commands;

if (args.Length == 0 || args[0] is "--help" or "-h")
{
    Console.WriteLine(CliOptions.HelpText);
    return 0;
}

using var cancellation = new CancellationTokenSource();
ConsoleCancelEventHandler cancel = (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};
Console.CancelKeyPress += cancel;
try
{
    return await BuildCommand.RunAsync(CliOptions.Parse(args), cancellation.Token);
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelled. Completed work was saved; use resume --work <directory>.");
    return 130;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Error: {exception.Message}");
    return 1;
}
finally
{
    Console.CancelKeyPress -= cancel;
}
