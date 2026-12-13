using Android.App;
using Android.Content;
using AndroidUri = global::Android.Net.Uri;

namespace UotanStudio.Android;

/// <summary>
/// Drives the Storage Access Framework picker and resolves a granted tree to a real filesystem directory.
/// <para>驱动存储访问框架选择器，并把已授权的目录树解析为真实文件系统目录。</para>
/// </summary>
/// <remarks>
/// The container provider is not required to expose a filesystem path, so resolution can legitimately fail. A failed
/// resolution is reported as <see langword="null"/> instead of a fabricated path: a caller that guessed a location
/// would write to a directory it was never granted. The grant itself is persisted with the system, so a later process
/// start recovers it without asking the user again.
/// <para>容器 provider 并不保证暴露文件系统路径，因此解析可能合法失败。失败以 <see langword="null"/> 报告，而不是伪造路径：
/// 猜出的位置会让调用方写入从未获授权的目录。授权本身由系统持久化，因此后续进程启动无需再次询问用户。</para>
/// </remarks>
public sealed class SafWorkDirectory
{
    /// <summary>
    /// The request code the activity must forward back to this type.
    /// <para>Activity 必须回传给本类型的请求码。</para>
    /// </summary>
    public const int RequestCode = 4101;

    private const string PreferencesName = "uotan-saf";
    private const string TreeUriKey = "tree-uri";
    private const string PathColumn = "_data";

    private readonly Context _context;

    /// <summary>
    /// Initializes the picker over the context that receives the grant.
    /// <para>在接收授权的上下文上初始化选择器。</para>
    /// </summary>
    /// <param name="context">The activity performing the pick. <para>执行选择的 Activity。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is null.
    /// <para><paramref name="context"/> 为 null 时抛出。</para></exception>
    public SafWorkDirectory(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>
    /// Creates the intent that asks the user for a directory tree.
    /// <para>创建请求用户选择目录树的意图。</para>
    /// </summary>
    /// <returns>The picker intent. <para>选择器意图。</para></returns>
    public static Intent CreatePickerIntent()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        return intent;
    }

    /// <summary>
    /// Accepts a picker result, persists the grant and resolves it to a directory.
    /// <para>接受选择器结果、持久化授权并解析为目录。</para>
    /// </summary>
    /// <param name="requestCode">The result request code. <para>结果请求码。</para></param>
    /// <param name="resultCode">The result code. <para>结果码。</para></param>
    /// <param name="data">The result intent carrying the tree URI. <para>携带目录树 URI 的结果意图。</para></param>
    /// <returns>The resolved directory, or <see langword="null"/> when the pick was cancelled or unresolvable.
    /// <para>解析出的目录；取消或无法解析时为 <see langword="null"/>。</para></returns>
    public string? Accept(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode || resultCode != Result.Ok || data?.Data is not { } tree)
        {
            return null;
        }

        try
        {
            _context.ContentResolver?.TakePersistableUriPermission(
                tree, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
        catch (Java.Lang.SecurityException)
        {
            return null;
        }

        Preferences.Edit()?.PutString(TreeUriKey, tree.ToString())?.Apply();
        return ResolvePath(_context, tree);
    }

    /// <summary>
    /// Recovers the previously granted tree, re-asserting the persisted permission.
    /// <para>恢复此前授权的目录树，并重新声明持久化权限。</para>
    /// </summary>
    /// <returns>The resolved directory, or <see langword="null"/> when nothing usable was persisted.
    /// <para>解析出的目录；没有可用持久化记录时为 <see langword="null"/>。</para></returns>
    public string? Restore()
    {
        var stored = Preferences.GetString(TreeUriKey, null);
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }

        AndroidUri? tree;
        try
        {
            tree = AndroidUri.Parse(stored);
        }
        catch (Exception)
        {
            return null;
        }

        if (tree is null)
        {
            return null;
        }

        try
        {
            _context.ContentResolver?.TakePersistableUriPermission(
                tree, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
        catch (Java.Lang.SecurityException)
        {
            Preferences.Edit()?.Remove(TreeUriKey)?.Apply();
            return null;
        }

        return ResolvePath(_context, tree);
    }

    /// <summary>
    /// Resolves a tree URI to a filesystem directory when the provider exposes one.
    /// <para>当 provider 暴露文件系统路径时，把目录树 URI 解析为目录。</para>
    /// </summary>
    /// <param name="context">The context whose resolver answers the query. <para>其解析器回答查询的上下文。</para></param>
    /// <param name="tree">The granted tree URI. <para>已授权的目录树 URI。</para></param>
    /// <returns>The absolute directory, or <see langword="null"/> when the provider exposes no path.
    /// <para>绝对目录；provider 不暴露路径时为 <see langword="null"/>。</para></returns>
    public static string? ResolvePath(Context context, AndroidUri tree)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tree);

        try
        {
            using var cursor = context.ContentResolver?.Query(tree, [PathColumn], null, null, null);
            if (cursor is null || !cursor.MoveToFirst())
            {
                return null;
            }

            var column = cursor.GetColumnIndex(PathColumn);
            if (column < 0)
            {
                return null;
            }

            var path = cursor.GetString(column);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch (Exception exception) when (exception is Java.Lang.SecurityException or Java.Lang.Exception)
        {
            return null;
        }
    }

    private ISharedPreferences Preferences =>
        _context.GetSharedPreferences(PreferencesName, FileCreationMode.Private)
        ?? throw new InvalidOperationException("The app has no shared preferences.");
}