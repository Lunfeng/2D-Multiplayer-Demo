using System;
using Game.Replay;

try
{
    if (args.Length != 0 && args[0] == "compare")
        ReplayTool.Compare(args);
    else
        ReplayTool.Run(args, $"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}/{System.Runtime.InteropServices.RuntimeInformation.OSDescription}/{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
