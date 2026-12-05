namespace UotanStudio.Comm.Protocols.Edl;

/// <summary>
/// Immutable value describing the wire-level fields of a Firehose <c>&lt;configure&gt;</c> command. It lets the
/// builder stay a static pure function while callers that already resolved their configuration snapshot can
/// emit XML without handing a mutable <see cref="FirehoseConfiguration"/> object to the builder. The default
/// values mirror <see cref="FirehoseConfiguration"/> so the two overloads agree on the wire.
/// <para>描述 Firehose <c>&lt;configure&gt;</c> 命令线上字段的不可变值。它让构建器保持静态纯函数：已解析好配置快照的
/// 调用方可以生成 XML，而无需把可变 <see cref="FirehoseConfiguration"/> 对象交给构建器。默认值与
/// <see cref="FirehoseConfiguration"/> 一致，使两个重载在线上保持一致。</para>
/// </summary>
/// <param name="MemoryName">The <c>MemoryName</c> attribute value.<para><c>MemoryName</c> 属性值。</para></param>
/// <param name="Verbose">The <c>Verbose</c> attribute value.<para><c>Verbose</c> 属性值。</para></param>
/// <param name="AlwaysValidate">The <c>AlwaysValidate</c> attribute value.
/// <para><c>AlwaysValidate</c> 属性值。</para></param>
/// <param name="MaxDigestTableSizeInBytes">The <c>MaxDigestTableSizeInBytes</c> attribute value.
/// <para><c>MaxDigestTableSizeInBytes</c> 属性值。</para></param>
/// <param name="MaxPayloadSizeToTarget">The <c>MaxPayloadSizeToTargetInBytes</c> attribute value.
/// <para><c>MaxPayloadSizeToTargetInBytes</c> 属性值。</para></param>
/// <param name="ZlpAwareHost">Whether the <c>ZlpAwareHost</c> attribute is emitted as 1.
/// <para><c>ZlpAwareHost</c> 属性是否输出为 1。</para></param>
/// <param name="SkipStorageInit">Optional <c>SkipStorageInit</c> attribute; 0 omits it.
/// <para>可选的 <c>SkipStorageInit</c> 属性；0 表示省略。</para></param>
/// <param name="SkipWrite">Optional <c>SkipWrite</c> attribute; 0 omits it.
/// <para>可选的 <c>SkipWrite</c> 属性；0 表示省略。</para></param>
/// <param name="SkipSettingMinClocks">Optional <c>SkipSettingMinClocks</c> attribute; 0 omits it.
/// <para>可选的 <c>SkipSettingMinClocks</c> 属性；0 表示省略。</para></param>
/// <param name="SkipSettingMaxClocks">Optional <c>SkipSettingMaxClocks</c> attribute; 0 omits it.
/// <para>可选的 <c>SkipSettingMaxClocks</c> 属性；0 表示省略。</para></param>
/// <param name="TargetName">Optional <c>TargetName</c> attribute; <see langword="null"/> omits it.
/// <para>可选的 <c>TargetName</c> 属性；<see langword="null"/> 表示省略。</para></param>
/// <param name="Slot">Optional <c>slot</c> attribute; 0 omits it.
/// <para>可选的 <c>slot</c> 属性；0 表示省略。</para></param>
/// <param name="StorageSlot">Optional <c>StorageSlot</c> attribute; 0 omits it.
/// <para>可选的 <c>StorageSlot</c> 属性；0 表示省略。</para></param>
/// <param name="NandPagesPerBlock">Optional <c>PAGES_PER_BLOCK</c> attribute; 0 omits it.
/// <para>可选的 <c>PAGES_PER_BLOCK</c> 属性；0 表示省略。</para></param>
internal sealed record FirehoseConfigureCommandSpec(
    string MemoryName = "ufs",
    int Verbose = 0,
    int AlwaysValidate = 0,
    long MaxDigestTableSizeInBytes = 8192,
    long MaxPayloadSizeToTarget = 1048576,
    bool ZlpAwareHost = true,
    int SkipStorageInit = 0,
    int SkipWrite = 0,
    int SkipSettingMinClocks = 0,
    int SkipSettingMaxClocks = 0,
    string? TargetName = null,
    int Slot = 0,
    int StorageSlot = 0,
    long NandPagesPerBlock = 0);