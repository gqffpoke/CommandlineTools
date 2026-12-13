using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>Windows Shellのファイル操作を予約し、まとめて実行するCOMインターフェイスです。</summary>
/// <remarks>ネイティブのメソッドテーブルと同じ順番で宣言します。各メソッドのHRESULTによる失敗はマネージド例外として伝わります。</remarks>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
internal partial interface IFileOperation
{
    /// <summary>すべての操作について進捗通知を受け取るシンクを登録します。</summary>
    /// <param name="sink">ネイティブの進捗シンクへのポインターです。</param>
    /// <param name="cookie">通知登録の解除に使う識別子を受け取ります。</param>
    void Advise(nint sink, out uint cookie);

    /// <summary>進捗通知の登録を解除します。</summary>
    /// <param name="cookie"><see cref="Advise" /> が返した登録識別子です。</param>
    void Unadvise(uint cookie);

    /// <summary>予約したファイル操作に適用するオプションを設定します。</summary>
    /// <param name="flags">ゴミ箱の利用やユーザーインターフェイスの表示を指定するShellの操作フラグです。</param>
    void SetOperationFlags(uint flags);

    /// <summary>進捗メッセージ用の予約済みのメソッドです。</summary>
    /// <param name="message">進捗メッセージのUTF-16文字列へのポインターです。</param>
    void SetProgressMessage(nint message);

    /// <summary>操作の進捗を表示するダイアログを設定します。</summary>
    /// <param name="dialog">ネイティブの進捗ダイアログへのポインターです。</param>
    void SetProgressDialog(nint dialog);

    /// <summary>項目へ適用するプロパティ変更を設定します。</summary>
    /// <param name="properties">適用するプロパティ変更の一覧へのポインターです。</param>
    void SetProperties(nint properties);

    /// <summary>ダイアログを表示する際の親ウィンドウを指定します。</summary>
    /// <param name="owner">親ウィンドウのネイティブハンドルです。</param>
    void SetOwnerWindow(nint owner);

    /// <summary>単一の項目へのプロパティ適用を予約します。</summary>
    /// <param name="item">対象のShell項目へのポインターです。</param>
    void ApplyPropertiesToItem(nint item);

    /// <summary>複数の項目へのプロパティ適用を予約します。</summary>
    /// <param name="items">対象のShell項目の集合へのポインターです。</param>
    void ApplyPropertiesToItems(nint items);

    /// <summary>単一の項目の名前変更を予約します。</summary>
    /// <param name="item">名前を変更するShell項目へのポインターです。</param>
    /// <param name="name">新しい名前のUTF-16文字列へのポインターです。</param>
    /// <param name="sink">この操作のネイティブ進捗シンクです。通知が不要なら <c>0</c> です。</param>
    void RenameItem(nint item, nint name, nint sink);

    /// <summary>複数の項目の名前変更を予約します。</summary>
    /// <param name="items">名前を変更するShell項目の集合へのポインターです。</param>
    /// <param name="name">Shellに渡す新しい表示名のUTF-16文字列へのポインターです。</param>
    void RenameItems(nint items, nint name);

    /// <summary>単一の項目の移動を予約します。</summary>
    /// <param name="item">移動するShell項目へのポインターです。</param>
    /// <param name="destination">移動先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">移動後の名前へのポインターです。元の名前を使う場合は <c>0</c> です。</param>
    /// <param name="sink">この操作のネイティブ進捗シンクです。通知が不要なら <c>0</c> です。</param>
    void MoveItem(nint item, nint destination, nint name, nint sink);

    /// <summary>複数の項目を同じフォルダーへ移動する操作を予約します。</summary>
    /// <param name="items">移動するShell項目の集合へのポインターです。</param>
    /// <param name="destination">移動先フォルダーを表すShell項目へのポインターです。</param>
    void MoveItems(nint items, nint destination);

    /// <summary>単一の項目のコピーを予約します。</summary>
    /// <param name="item">コピー元のShell項目へのポインターです。</param>
    /// <param name="destination">コピー先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">コピー先での名前へのポインターです。元の名前を使う場合は <c>0</c> です。</param>
    /// <param name="sink">この操作のネイティブ進捗シンクです。通知が不要なら <c>0</c> です。</param>
    void CopyItem(nint item, nint destination, nint name, nint sink);

    /// <summary>複数の項目を同じフォルダーへコピーする操作を予約します。</summary>
    /// <param name="items">コピー元のShell項目の集合へのポインターです。</param>
    /// <param name="destination">コピー先フォルダーを表すShell項目へのポインターです。</param>
    void CopyItems(nint items, nint destination);

    /// <summary>単一の項目の削除を予約し、実行時に通知するシンクを指定します。</summary>
    /// <param name="item">削除対象のShell項目へのポインターです。</param>
    /// <param name="sink">削除前に操作を制御し、削除後に結果を確認する進捗シンクです。</param>
    void DeleteItem(nint item, IFileOperationProgressSink sink);

    /// <summary>複数の項目の削除を予約します。</summary>
    /// <param name="items">削除対象のShell項目の集合へのポインターです。</param>
    void DeleteItems(nint items);

    /// <summary>指定されたフォルダー内での項目作成を予約します。</summary>
    /// <param name="destination">作成先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="attributes">作成する項目のファイル属性です。</param>
    /// <param name="name">作成する項目の名前のUTF-16文字列へのポインターです。</param>
    /// <param name="template">テンプレート名へのポインターです。テンプレートを使わなければ <c>0</c> です。</param>
    /// <param name="sink">この操作のネイティブ進捗シンクです。通知が不要なら <c>0</c> です。</param>
    void NewItem(nint destination, uint attributes, nint name, nint template, nint sink);

    /// <summary>予約したファイル操作を実行し、登録された進捗シンクに通知します。</summary>
    /// <remarks>実行後に <see cref="GetAnyOperationsAborted" /> を呼び、個別の操作が中止されたかを確認できます。</remarks>
    void PerformOperations();

    /// <summary>実行した操作のうち、完了前に中止されたものがあるか確認します。</summary>
    /// <param name="aborted">少なくとも1件が中止された場合は0以外、すべて完了した場合は <c>0</c> を受け取ります。</param>
    void GetAnyOperationsAborted(out int aborted);
}

/// <summary>Shellのファイル操作の前後と進捗を受け取るCOMコールバックです。</summary>
/// <remarks><c>Pre</c> で始まるメソッドは操作の実行前に呼ばれ、失敗のHRESULTを返すと操作を中断できます。</remarks>
[GeneratedComInterface(Options = ComInterfaceOptions.ManagedObjectWrapper)]
[Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2")]
internal partial interface IFileOperationProgressSink
{
    /// <summary>一連のファイル操作が始まる直前に呼ばれます。</summary>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int StartOperations();

    /// <summary>最後のファイル操作が完了した後に呼ばれます。</summary>
    /// <param name="result">一連のファイル操作の結果を示すHRESULTです。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int FinishOperations(int result);

    /// <summary>項目の名前変更を始める直前に呼ばれます。</summary>
    /// <param name="flags">Shellが適用する転送フラグです。</param>
    /// <param name="item">名前を変更するShell項目へのポインターです。</param>
    /// <param name="name">変更後の名前のUTF-16文字列へのポインターです。</param>
    /// <returns>操作の続行可否を示すHRESULTです。</returns>
    [PreserveSig]
    int PreRenameItem(uint flags, nint item, nint name);

    /// <summary>項目の名前変更を試みた後に呼ばれます。</summary>
    /// <param name="flags">Shellが適用した転送フラグです。</param>
    /// <param name="item">名前変更前のShell項目へのポインターです。</param>
    /// <param name="name">要求した名前のUTF-16文字列へのポインターです。</param>
    /// <param name="result">名前変更の結果を示すHRESULTです。</param>
    /// <param name="created">変更後のShell項目へのポインターです。項目が得られなければ <c>0</c> です。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int PostRenameItem(uint flags, nint item, nint name, int result, nint created);

    /// <summary>項目の移動を始める直前に呼ばれます。</summary>
    /// <param name="flags">Shellが適用する転送フラグです。</param>
    /// <param name="item">移動するShell項目へのポインターです。</param>
    /// <param name="destination">移動先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">移動後に指定した名前へのポインターです。名前の指定を省略した場合は <c>0</c> です。</param>
    /// <returns>操作の続行可否を示すHRESULTです。</returns>
    [PreserveSig]
    int PreMoveItem(uint flags, nint item, nint destination, nint name);

    /// <summary>項目の移動を試みた後に呼ばれます。</summary>
    /// <param name="flags">Shellが適用した転送フラグです。</param>
    /// <param name="item">移動前のShell項目へのポインターです。</param>
    /// <param name="destination">移動先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">移動後に指定した名前へのポインターです。名前の指定を省略した場合は <c>0</c> です。</param>
    /// <param name="result">移動の結果を示すHRESULTです。</param>
    /// <param name="created">移動後のShell項目へのポインターです。項目が得られなければ <c>0</c> です。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created);

    /// <summary>項目のコピーを始める直前に呼ばれます。</summary>
    /// <param name="flags">Shellが適用する転送フラグです。</param>
    /// <param name="item">コピー元のShell項目へのポインターです。</param>
    /// <param name="destination">コピー先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">コピー先に指定した名前へのポインターです。名前の指定を省略した場合は <c>0</c> です。</param>
    /// <returns>操作の続行可否を示すHRESULTです。</returns>
    [PreserveSig]
    int PreCopyItem(uint flags, nint item, nint destination, nint name);

    /// <summary>項目のコピーを試みた後に呼ばれます。</summary>
    /// <param name="flags">Shellが適用した転送フラグです。</param>
    /// <param name="item">コピー元のShell項目へのポインターです。</param>
    /// <param name="destination">コピー先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">コピー先に指定した名前へのポインターです。名前の指定を省略した場合は <c>0</c> です。</param>
    /// <param name="result">コピーの結果を示すHRESULTです。</param>
    /// <param name="created">コピー先にできたShell項目へのポインターです。項目が得られなければ <c>0</c> です。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created);

    /// <summary>項目の削除を始める直前に呼ばれます。</summary>
    /// <param name="flags">ゴミ箱の利用可否などを表すShellの転送フラグです。</param>
    /// <param name="item">削除対象のShell項目へのポインターです。</param>
    /// <returns>操作の続行可否を示すHRESULTです。</returns>
    [PreserveSig]
    int PreDeleteItem(uint flags, nint item);

    /// <summary>項目の削除を試みた後に呼ばれます。</summary>
    /// <param name="flags">Shellが適用した転送フラグです。</param>
    /// <param name="item">削除前のShell項目へのポインターです。</param>
    /// <param name="result">削除の結果を示すHRESULTです。</param>
    /// <param name="recycled">ゴミ箱に作成されたShell項目へのポインターです。項目が得られなければ <c>0</c> です。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int PostDeleteItem(uint flags, nint item, int result, nint recycled);

    /// <summary>項目の作成を始める直前に呼ばれます。</summary>
    /// <param name="flags">Shellが適用する転送フラグです。</param>
    /// <param name="destination">作成先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">項目の名前のUTF-16文字列へのポインターです。</param>
    /// <returns>操作の続行可否を示すHRESULTです。</returns>
    [PreserveSig]
    int PreNewItem(uint flags, nint destination, nint name);

    /// <summary>項目の作成を試みた後に呼ばれます。</summary>
    /// <param name="flags">Shellが適用した転送フラグです。</param>
    /// <param name="destination">作成先フォルダーを表すShell項目へのポインターです。</param>
    /// <param name="name">要求した名前のUTF-16文字列へのポインターです。</param>
    /// <param name="template">作成に使ったテンプレートの名前へのポインターです。未指定なら <c>0</c> です。</param>
    /// <param name="attributes">作成に使ったファイル属性です。</param>
    /// <param name="result">項目の作成結果を示すHRESULTです。</param>
    /// <param name="created">作成したShell項目へのポインターです。項目が得られなければ <c>0</c> です。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created);

    /// <summary>一連のファイル操作の進捗の目安を受け取ります。</summary>
    /// <param name="total">Shellが見積もった作業量の合計です。</param>
    /// <param name="completed">完了した作業量の見積もりです。</param>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int UpdateProgress(uint total, uint completed);

    /// <summary>タイマーのリセット用に予約されたコールバックです。</summary>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int ResetTimer();

    /// <summary>タイマーの一時停止用に予約されたコールバックです。</summary>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int PauseTimer();

    /// <summary>タイマーの再開用に予約されたコールバックです。</summary>
    /// <returns>通知への応答を示すHRESULTです。</returns>
    [PreserveSig]
    int ResumeTimer();
}
