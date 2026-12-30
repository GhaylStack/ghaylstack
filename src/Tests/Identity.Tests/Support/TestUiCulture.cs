using System.Globalization;
using System.Runtime.CompilerServices;

namespace Identity.Tests.Support;

internal static class TestUiCulture
{
    [ModuleInitializer]
    internal static void Pin()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = english;
        CultureInfo.DefaultThreadCurrentUICulture = english;
    }
}
