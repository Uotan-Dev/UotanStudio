namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Port data type of a node connector, used to constrain connection compatibility
/// and to mark output types on the node icon.
/// <para>节点端口数据类型，用于约束连接兼容性与在节点图标上标记输出类型。</para>
/// </summary>
public enum NodePortType
{
    /// <summary>Wildcard for ordinary data only. <para>普通数据通配类型，不匹配流程。</para></summary>
    Any,

    /// <summary>Flow-control signal (Start/End/Branch, etc.). <para>流程控制信号（Start/End/Branch 等）。</para></summary>
    Flow = 2,

    /// <summary>File or directory path. <para>文件或目录路径。</para></summary>
    Path,

    /// <summary>Binary data. <para>二进制数据。</para></summary>
    Data,

    /// <summary>Text string. <para>文本字符串。</para></summary>
    Text,

    /// <summary>Number. <para>数值。</para></summary>
    Number,

    /// <summary>Boolean value. <para>布尔值。</para></summary>
    Boolean,

    /// <summary>Execution-owned patch directory and its staged file overlay.</summary>
    PatchWorkspace,

    /// <summary>Immutable package resource reference with verified consumption.</summary>
    PatchAsset,
    /// <summary>Immutable configuration edits for one image rebuild.</summary>
    ImageEdits,
    /// <summary>Declarative user-interface component, never a native control.</summary>
    UiComponent,
    /// <summary>Validated declarative form layout and field schema.</summary>
    UiForm,
    /// <summary>Named typed values returned by an operation.</summary>
    Record,
    /// <summary>Ordered collection of values.</summary>
    List,
    /// <summary>File-backed artifact reference for bounded processing.</summary>
    Artifact,
    Document,

    /// <summary>File path. <para>文件路径。</para></summary>
    FilePath,

    /// <summary>Directory path. <para>目录路径。</para></summary>
    DirectoryPath,

    /// <summary>Disk or firmware image file path. <para>磁盘或固件镜像文件路径。</para></summary>
    ImagePath,

    /// <summary>Ordered list of file paths. <para>有序文件路径列表。</para></summary>
    FileList,

    /// <summary>Ordered list of directory paths. <para>有序目录路径列表。</para></summary>
    DirectoryList,

    /// <summary>Ordered list of image file paths. <para>有序镜像文件路径列表。</para></summary>
    ImageList,

    /// <summary>Ordered list of text values. <para>有序文本列表。</para></summary>
    TextList,

    /// <summary>Ordered list of numbers. <para>有序数值列表。</para></summary>
    NumberList,

    /// <summary>Direct bytes only, never a file or stream.<para>仅直接字节值，不接受文件或流。</para></summary>
    ByteValue = 32,
}