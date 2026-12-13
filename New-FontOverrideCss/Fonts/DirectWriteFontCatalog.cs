using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.DirectWrite;
using static Windows.Win32.Graphics.DirectWrite.DWRITE_INFORMATIONAL_STRING_ID;
using New_FontOverrideCss.Configuration;

namespace New_FontOverrideCss.Fonts;

/// <summary>システムのフォントを列挙し、COM参照を残さずに名前と属性を返す。</summary>
internal static unsafe class DirectWriteFontCatalog
{
    public static List<InstalledFont> Enumerate()
    {
        PInvoke.DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED,
            out IDWriteFactory* factory).ThrowOnFailure();
        IDWriteFontCollection* collection = null;
        try
        {
            factory->GetSystemFontCollection(&collection, false);
            List<InstalledFont> result = [];
            for (uint i = 0; i < collection->GetFontFamilyCount(); i++)
            {
                IDWriteFontFamily* family;
                collection->GetFontFamily(i, &family);
                try
                {
                    ReadFamily(family, result);
                }
                finally
                {
                    family->Release();
                }
            }
            return result;
        }
        finally
        {
            if (collection != null)
            {
                collection->Release();
            }
            factory->Release();
        }
    }

    private static void ReadFamily(IDWriteFontFamily* family, List<InstalledFont> result)
    {
        IDWriteLocalizedStrings* names;
        family->GetFamilyNames(&names);
        var families = ReadNames(names);
        for (uint i = 0; i < family->GetFontCount(); i++)
        {
            IDWriteFont* font;
            family->GetFont(i, &font);
            try
            {
                // DirectWrite が合成した斜体や太字は独立したローカルフェイスではない。
                if (font->GetSimulations() != 0)
                {
                    continue;
                }
                font->GetFaceNames(&names);
                var style = font->GetStyle() switch
                {
                    DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_ITALIC => Style.Italic,
                    DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_OBLIQUE => Style.Oblique,
                    _ => Style.Normal
                };
                result.Add(new(families, ReadNames(names),
                    Info(font, DWRITE_INFORMATIONAL_STRING_FULL_NAME),
                    Info(font, DWRITE_INFORMATIONAL_STRING_POSTSCRIPT_NAME),
                    (int)font->GetWeight(), style));
            }
            finally
            {
                font->Release();
            }
        }
    }

    private static LocalName[] Info(IDWriteFont* font, DWRITE_INFORMATIONAL_STRING_ID id)
    {
        IDWriteLocalizedStrings* names;
        BOOL exists;
        font->GetInformationalStrings(id, &names, &exists);
        return exists && names != null ? ReadNames(names) : [];
    }

    // 呼び出し側から参照の所有権を引き取る。
    private static LocalName[] ReadNames(IDWriteLocalizedStrings* names)
    {
        try
        {
            var result = new LocalName[names->GetCount()];
            for (uint i = 0; i < result.Length; i++)
            {
                uint localeLength, length;
                names->GetLocaleNameLength(i, &localeLength);
                names->GetStringLength(i, &length);
                fixed (char* buffer = new char[Math.Max(localeLength, length) + 1])
                {
                    names->GetLocaleName(i, buffer, localeLength + 1);
                    string locale = new(buffer);
                    names->GetString(i, buffer, length + 1);
                    result[i] = new(locale, new string(buffer));
                }
            }
            return result;
        }
        finally
        {
            names->Release();
        }
    }
}
