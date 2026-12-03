namespace UotanStudio.Messages;

/// <summary>
/// Message requesting that the add-sub-project form opens.
/// <para>请求打开「添加子项目」表单的消息。</para>
/// </summary>
public sealed class AddSubProjectRequestMessage(IReadOnlyList<string>? initialImagePaths = null)
{
    /// <summary>
    /// Container files to prefill into the create-sub-project form when it opens.
    /// <para>打开创建子项目窗口时要预填进镜像输入框的容器文件路径。</para>
    /// </summary>
    public IReadOnlyList<string> InitialImagePaths { get; } = initialImagePaths ?? [];
}