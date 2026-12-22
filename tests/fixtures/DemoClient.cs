using System.Reflection;
using System.Threading;

// A local test product with no built-in match and no networking. Built only
// by Windows CI into its own EXE with a matching version resource.
[assembly: AssemblyProduct("LeiRoute示例游戏加速器")]
internal static class DemoClient
{
    static void Main() { Thread.Sleep(30000); }
}
