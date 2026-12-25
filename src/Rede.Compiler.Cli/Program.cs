using Rede.Compiler.Cli;

using var stdin = Console.OpenStandardInput();
using var stdout = Console.OpenStandardOutput();
using var stderr = new StreamWriter(Console.OpenStandardError(), CliApp.Utf8) { AutoFlush = true, NewLine = "\n" };
return CliApp.Run(args, stdin, stdout, stderr);
