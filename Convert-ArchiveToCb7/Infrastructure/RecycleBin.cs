using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>Windows Shellを使い、ファイルをゴミ箱に移した結果を確認します。</summary>
internal static partial class RecycleBin
{
    private const uint Silent = 0x0004;
    private const uint NoErrorUi = 0x0400;
    private const uint RecycleOnDelete = 0x00080000;
    private const uint ApartmentThreaded = 0x2;
    private const uint InProcessServer = 0x1;

    private static readonly Guid FileOperationClass = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    private static readonly Guid ShellItemInterface = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    /// <summary>ファイル1件をゴミ箱へ移し、Shellが移動後の項目を返したことを確認します。</summary>
    /// <param name="path">移動する既存ファイルの絶対パスです。</param>
    /// <remarks>WindowsのSTAスレッドから呼び出します。ゴミ箱への移動が可能な場合に限って削除操作を許可します。</remarks>
    /// <exception cref="IOException">操作が中止されたか、移動先の項目を確認できないか、元のパスにファイルが残っています。</exception>
    /// <exception cref="COMException">Shellの初期化、項目の取得、またはファイル操作がCOMエラーを返しました。</exception>
    internal static void Send(string path)
    {
        Marshal.ThrowExceptionForHR(CoInitializeEx(0, ApartmentThreaded));
        try
        {
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, ShellItemInterface, out var item));
            try
            {
                Marshal.ThrowExceptionForHR(CoCreateInstance(
                    FileOperationClass, 0, InProcessServer, typeof(IFileOperation).GUID, out var operation));
                try
                {
                    var sink = new RecycleProgressSink();
                    operation.SetOperationFlags(RecycleOnDelete | Silent | NoErrorUi);
                    operation.DeleteItem(item, sink);
                    operation.PerformOperations();
                    operation.GetAnyOperationsAborted(out var aborted);
                    if (aborted != 0 || !sink.Recycled || File.Exists(path))
                    {
                        throw new IOException($"ゴミ箱への移動を確認できませんでした。 {path}");
                    }
                }
                finally
                {
                    ((ComObject)(object)operation).FinalRelease();
                }
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            CoUninitialize();
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint apartment);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid classId, nint outer, uint classContext, in Guid iid,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IFileOperation>))]
        out IFileOperation operation);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid iid, out nint item);
}
