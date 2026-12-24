param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPipeName,
    [Parameter(Mandatory = $true)]
    [string]$InputPipeName,
    [int]$ParentPid = 0
)

$source = @'
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

public static class InFalsusConsoleHostProgram
{
    public static void Run(string outputPipeName, string inputPipeName, int parentPid)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        try { Console.InputEncoding = new UTF8Encoding(false); } catch { }

        if (parentPid > 0)
        {
            Thread parentWatchThread = new Thread(delegate()
            {
                try
                {
                    Process parent = Process.GetProcessById(parentPid);
                    parent.WaitForExit();
                }
                catch
                {
                }
                Environment.Exit(0);
            });
            parentWatchThread.IsBackground = true;
            parentWatchThread.Start();
        }

        using (NamedPipeClientStream outputPipe = new NamedPipeClientStream(".", outputPipeName, PipeDirection.In))
        using (NamedPipeClientStream inputPipe = new NamedPipeClientStream(".", inputPipeName, PipeDirection.Out))
        {
            outputPipe.Connect(15000);
            inputPipe.Connect(15000);

            Encoding utf8 = new UTF8Encoding(false);
            StreamReader reader = new StreamReader(outputPipe, utf8, false, 4096, true);
            StreamWriter writer = new StreamWriter(inputPipe, utf8, 4096, true);
            writer.AutoFlush = true;

            Thread outputThread = new Thread(delegate()
            {
                try
                {
                    while (true)
                    {
                        string line = reader.ReadLine();
                        if (line == null)
                            break;

                        if (line.Length == 0)
                        {
                            Console.WriteLine();
                            continue;
                        }

                        char tag = line[0];
                        string text = line.Substring(1);
                        if (tag == 'o')
                            Console.WriteLine(text);
                        else if (tag == 'w' || tag == 'p')
                            Console.Write(text);
                        else if (tag == 'c')
                        {
                            try { Console.Clear(); } catch { }
                        }
                    }
                }
                catch
                {
                }

                Environment.Exit(0);
            });
            outputThread.IsBackground = true;
            outputThread.Start();

            try
            {
                while (true)
                {
                    string line = Console.ReadLine();
                    if (line == null)
                        break;
                    writer.WriteLine(line);
                }
            }
            catch
            {
            }
        }
    }
}
'@

Add-Type -TypeDefinition $source -Language CSharp
[InFalsusConsoleHostProgram]::Run($OutputPipeName, $InputPipeName, $ParentPid)
