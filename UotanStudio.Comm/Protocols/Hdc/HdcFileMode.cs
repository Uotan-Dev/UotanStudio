namespace UotanStudio.Comm.Protocols.Hdc;

/// <summary>Unix metadata requested for one HDC upload entry.
/// <para>为一个 HDC 上传条目请求的 Unix 元数据。</para></summary>
/// <param name="Permissions">Unix permission and special bits, excluding the file type.
/// <para>Unix 权限和特殊位，不含文件类型。</para></param>
/// <param name="UserId">Target numeric user ID. <para>目标数字用户 ID。</para></param>
/// <param name="GroupId">Target numeric group ID. <para>目标数字组 ID。</para></param>
/// <param name="Context">Optional SELinux context; empty leaves the label unchanged.
/// <para>可选的 SELinux 上下文；空字符串表示不更改标签。</para></param>
public sealed record HdcFileMode(UnixFileMode Permissions, uint UserId, uint GroupId, string Context = "");