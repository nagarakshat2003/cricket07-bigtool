using System;

namespace BigTool
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            return Commands.Run(args, Console.Out, Console.Error);
        }
    }
}
