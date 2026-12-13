using System.Text;
using ConsoleAppFramework;
using New_FontOverrideCss.Configuration;
using New_FontOverrideCss.Css;
using New_FontOverrideCss.Fonts;
using New_FontOverrideCss.Infrastructure;
using New_FontOverrideCss.UserCss;

namespace New_FontOverrideCss;

internal static class Program
{
    private static void Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        ConsoleApp.LogError = message =>
        {
            Console.Error.WriteLine($"エラー: {message}");
            Environment.ExitCode = 2;
        };
        var app = ConsoleApp.Create();
        app.Add("", Generate);
        app.Add("inspect", Inspect);
        app.Run(args);
    }

    /// <summary>YAMLからフォント置換用CSSを生成します。</summary>
    /// <param name="config">-c, 設定ファイル（既定はカレントディレクトリのconfig.yaml）。</param>
    /// <param name="output">-o, 出力ファイル（省略または - で標準出力）。</param>
    /// <param name="overwrite">既存の出力ファイルを上書きします。</param>
    /// <param name="checkFonts">ローカルフォントを確認します。UserCSSでは選択候補も対象です。</param>
    /// <param name="usercss">Stylus用のUserCSS（LESS）を生成します。</param>
    public static int Generate(string config = "config.yaml", string? output = null,
        bool overwrite = false, bool checkFonts = false, bool usercss = false)
    {
        if (overwrite && output is null or "-")
        {
            Console.Error.WriteLine("エラー: --overwrite には出力ファイルの指定が必要です。");
            return 2;
        }

        return Execute(() =>
        {
            string input = Path.GetFullPath(config);
            var settings = ConfigParser.Parse(File.ReadAllBytes(input), usercss);
            if (checkFonts)
            {
                FontInspector.Check(settings, DirectWriteFontCatalog.Enumerate(), usercss);
            }
            string css = usercss ? UserCssGenerator.Generate(settings) : CssGenerator.Generate(settings);
            CssOutput.Write(css, input, output, overwrite);
        });
    }

    /// <summary>インストール済みフォントの名前と属性を調べます。</summary>
    /// <param name="query">部分一致で検索する名前（省略時は全件）。</param>
    public static int Inspect([Argument] string? query = null) => Execute(() =>
    {
        bool found = false;
        foreach (var font in FontInspector.Search(DirectWriteFontCatalog.Enumerate(), query))
        {
            FontInspector.Print(font);
            found = true;
        }
        if (!found)
        {
            Console.Error.WriteLine("該当するフォントが見つかりませんでした。");
        }
    });

    private static int Execute(Action command)
    {
        try
        {
            command();
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"エラー: {ex.Message}");
            return 1;
        }
    }
}
