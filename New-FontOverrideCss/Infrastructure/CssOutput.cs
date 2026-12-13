namespace New_FontOverrideCss.Infrastructure;

/// <summary>同じディレクトリで書き込みを完了してから、出力ファイルを公開する。</summary>
internal static class CssOutput
{
    public static void Write(string css, string input, string? output, bool overwrite)
    {
        if (output is null or "-")
        {
            Console.Write(css);
            return;
        }

        string path = Path.GetFullPath(output);
        if (Directory.Exists(path) || Path.GetFileName(path).Length == 0 ||
            path[Path.GetPathRoot(path)!.Length..].Contains(':'))
        {
            throw new IOException($"通常ファイルを指定してください。{path}");
        }

        if (File.Exists(path))
        {
            if (!overwrite)
            {
                throw new IOException($"出力先は既に存在します。上書きには --overwrite が必要です。{path}");
            }
            if (WindowsFileIdentity.AreSame(input, path))
            {
                throw new IOException($"設定ファイルには出力できません。{path}");
            }
        }

        string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var writer = new StreamWriter(stream))
                writer.Write(css);
            File.Move(temp, path, overwrite);
        }
        catch
        {
            stream.Dispose();
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"警告: 一時ファイルを削除できません。{temp}");
            }
            throw;
        }
        Console.WriteLine(path);
    }
}
