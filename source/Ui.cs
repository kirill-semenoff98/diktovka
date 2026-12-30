using System.Globalization;
using System.Reflection;

[assembly: AssemblyTitle("Diktovka")]
[assembly: AssemblyDescription("Offline speech to text for Windows")]
[assembly: AssemblyProduct("Diktovka")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

internal static class Ui {
    // Follow the Windows display language. Keyboard layout and speech are independent.
    internal static string Text(string russian,string english){
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru"?russian:english;
    }
}
