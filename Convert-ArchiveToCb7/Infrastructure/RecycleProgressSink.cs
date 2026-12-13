using System.Runtime.InteropServices.Marshalling;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>ゴミ箱へ移せる削除を許可し、その結果をShellの通知から確認します。</summary>
/// <remarks>名前変更、移動、コピー、項目作成は事前通知で中止します。結果の記録を伴わない通知には成功を返します。</remarks>
[GeneratedComClass]
internal sealed partial class RecycleProgressSink : IFileOperationProgressSink
{
    private const uint DeleteRecycleIfPossible = 0x80;
    private const int Abort = unchecked((int)0x80004004);

    /// <summary>Shellの完了通知でゴミ箱への移動を確認したかどうかを取得します。</summary>
    /// <value>削除の結果が成功で、ゴミ箱に作成された項目が返された場合に <see langword="true" /> です。</value>
    public bool Recycled { get; private set; }

    /// <inheritdoc />
    /// <returns>ゴミ箱へ移せることを示すフラグがある場合は <c>S_OK</c>、それ以外は <c>E_ABORT</c> です。</returns>
    public int PreDeleteItem(uint flags, nint item) => (flags & DeleteRecycleIfPossible) != 0 ? 0 : Abort;

    /// <inheritdoc />
    /// <remarks>Shellが返した結果と移動後の項目から <see cref="Recycled" /> を更新します。</remarks>
    /// <returns>削除の結果を記録して <c>S_OK</c> を返します。</returns>
    public int PostDeleteItem(uint flags, nint item, int result, nint recycled)
    {
        Recycled = result >= 0 && recycled != 0;
        return 0;
    }

    /// <inheritdoc />
    public int StartOperations() => 0;

    /// <inheritdoc />
    public int FinishOperations(int result) => 0;

    /// <inheritdoc />
    public int PreRenameItem(uint flags, nint item, nint name) => Abort;

    /// <inheritdoc />
    public int PostRenameItem(uint flags, nint item, nint name, int result, nint created) => 0;

    /// <inheritdoc />
    public int PreMoveItem(uint flags, nint item, nint destination, nint name) => Abort;

    /// <inheritdoc />
    public int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created) => 0;

    /// <inheritdoc />
    public int PreCopyItem(uint flags, nint item, nint destination, nint name) => Abort;

    /// <inheritdoc />
    public int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created) => 0;

    /// <inheritdoc />
    public int PreNewItem(uint flags, nint destination, nint name) => Abort;

    /// <inheritdoc />
    public int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result,
        nint created) => 0;

    /// <inheritdoc />
    public int UpdateProgress(uint total, uint completed) => 0;

    /// <inheritdoc />
    public int ResetTimer() => 0;

    /// <inheritdoc />
    public int PauseTimer() => 0;

    /// <inheritdoc />
    public int ResumeTimer() => 0;
}
