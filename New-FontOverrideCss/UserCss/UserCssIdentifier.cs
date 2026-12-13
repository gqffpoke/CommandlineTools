using System.Text;

namespace New_FontOverrideCss.UserCss;

/// <summary>select の選択肢IDにも使える文字だけで、順序に依存しない識別子を作る。</summary>
internal static class UserCssIdentifier
{
    public static string GroupId(string name) => Encode("group", name);
    public static string FamiliesId(string name) => Encode("families", name);
    public static string FontId(string name) => Encode("font", name);

    private static string Encode(string prefix, string name) =>
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? prefix + "_" + name.Replace('-', '_')
            : prefix + "x_" + Convert.ToHexString(Encoding.UTF8.GetBytes(name));
}
