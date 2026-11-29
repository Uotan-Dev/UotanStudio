namespace UotanStudio.Workflow.Templates;

/// <summary>
/// Built-in catalog of node-flow templates. The templates are pure data and carry no executable logic; consumers can
/// inspect <see cref="All"/> to build a picker or resolve one template by key through <see cref="TryGet"/>. Both the
/// catalog and every list it hands out are read-only and initialized once before any caller can observe them.
/// <para>内置节点流模板目录。模板是纯数据，不包含可执行逻辑；消费者可读取 <see cref="All"/> 构建选择列表，或通过
/// <see cref="TryGet"/> 按键解析单个模板。目录及其交出的每个列表均为只读，并在调用方可见之前一次性初始化完成。</para>
/// </summary>
public static class WorkflowTemplates
{
    private static readonly IReadOnlyList<WorkflowTemplate> Templates = Array.AsReadOnly(
    [
        new WorkflowTemplate(
            Key: "image-repack",
            Name: "镜像重打包",
            Summary: "解包镜像、修改内容后重新打包并输出。",
            Category: "固件处理",
            Steps: ["选择镜像", "解包固件容器", "修改配置", "重新打包", "校验签名", "输出文件"],
            RiskNotes: ["重新打包会改变镜像字节，需保留原始副本。", "签名校验失败时不要刷入设备。"]),
        new WorkflowTemplate(
            Key: "boot-cmdline",
            Name: "启动命令行修改",
            Summary: "修改启动镜像的命令行参数后重新签名。",
            Category: "固件处理",
            Steps: ["选择启动镜像", "解包启动镜像", "修改命令行参数", "重新打包启动镜像", "重新签名", "输出文件"],
            RiskNotes: ["参数错误可能导致设备无法启动。", "重新签名需使用设备信任的密钥。"]),
        new WorkflowTemplate(
            Key: "config-edit",
            Name: "配置编辑",
            Summary: "编辑镜像内的配置文件并输出修改后的镜像。",
            Category: "固件处理",
            Steps: ["选择镜像", "定位配置文件", "解包文件系统", "修改配置", "重新打包", "输出文件"],
            RiskNotes: ["配置格式错误可能导致系统启动异常。", "不要改动分区布局等关键配置。"]),
        new WorkflowTemplate(
            Key: "partition-backup",
            Name: "分区备份",
            Summary: "从设备读取指定分区并保存为镜像。",
            Category: "设备操作",
            Steps: ["连接设备", "选择分区", "读取分区数据", "校验读取结果", "保存镜像文件"],
            RiskNotes: ["读取失败时不要使用残缺镜像刷写。", "备份镜像含设备私有数据，需妥善保管。"]),
        new WorkflowTemplate(
            Key: "safe-flash",
            Name: "安全刷写",
            Summary: "核对设备与镜像后逐分区刷写并校验结果。",
            Category: "设备刷写",
            Steps: ["连接设备", "确认设备型号", "选择刷写镜像", "核对分区匹配", "执行刷写", "校验结果", "重启设备"],
            RiskNotes: ["会修改设备分区，运行前需确认", "刷写中断可能造成设备无法启动。", "确认镜像与设备型号匹配后再继续。"]),
        new WorkflowTemplate(
            Key: "ota-extract",
            Name: "OTA 包提取",
            Summary: "从 OTA 更新包中提取分区镜像并整理输出。",
            Category: "固件处理",
            Steps: ["选择 OTA 包", "解包更新容器", "提取分区镜像", "校验摘要", "输出文件"],
            RiskNotes: ["提取镜像来源未知，需校验签名后再使用。", "增量 OTA 只能与对应基线版本配合使用。"]),
        new WorkflowTemplate(
            Key: "wizard-boot-patch",
            Name: "Boot 镜像修补向导",
            Summary: "按向导步骤选择 boot 镜像与修补模式，完成解包、修改、回包与校验。",
            Category: "固件处理",
            Steps: ["显示输入表单", "选择 boot 镜像", "选择修补模式", "确认修补选项", "解包 boot", "修改配置", "回包", "校验", "显示结果"],
            RiskNotes: ["会写出新镜像，不会修改设备"])
    ]);

    private static readonly Dictionary<string, WorkflowTemplate> ByKey = BuildIndex();

    /// <summary>
    /// Gets every built-in template in catalog order; the returned list cannot be modified.
    /// <para>取得全部内置模板，按目录顺序排列；返回的列表不可修改。</para>
    /// </summary>
    /// <value>A read-only list of all templates. <para>包含全部模板的只读列表。</para></value>
    public static IReadOnlyList<WorkflowTemplate> All => Templates;

    /// <summary>
    /// Resolves a template by its exact, case-sensitive <see cref="WorkflowTemplate.Key"/>. A null, unknown or
    /// differently cased key yields <see langword="false"/> and a <see langword="null"/> result.
    /// <para>按完全匹配、区分大小写的 <see cref="WorkflowTemplate.Key"/> 解析模板。键为 null、未知或大小写不符时返回
    /// <see langword="false"/>，结果项为 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="key">The key to look up. <para>要查找的键。</para></param>
    /// <param name="template">The matching template, or <see langword="null"/> when no key matches.
    /// <para>匹配到的模板；没有匹配键时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when a template with that key exists; otherwise <see langword="false"/>.
    /// <para>存在该键的模板时为 <see langword="true"/>，否则为 <see langword="false"/>。</para></returns>
    public static bool TryGet(string key, out WorkflowTemplate? template)
    {
        if (key is null)
        {
            template = null;
            return false;
        }

        return ByKey.TryGetValue(key, out template);
    }

    private static Dictionary<string, WorkflowTemplate> BuildIndex()
    {
        var index = new Dictionary<string, WorkflowTemplate>(StringComparer.Ordinal);
        foreach (var template in Templates)
        {
            index.Add(template.Key, template);
        }

        return index;
    }
}