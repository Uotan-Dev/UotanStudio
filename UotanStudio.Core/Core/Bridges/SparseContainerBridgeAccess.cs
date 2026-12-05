namespace UotanStudio.Firmware.Core.Bridges;

/// <summary>Publishes the sparse-container service for cross-project filesystem access. <para>发布供跨项目文件系统访问的稀疏容器服务。</para></summary>
internal static class SparseContainerBridgeAccess
{
    private static ISparseContainerBridge? _registered;

    /// <summary>Registers the sparse-container implementation. <para>注册稀疏容器实现。</para></summary>
    /// <param name="bridge">The implementation to register. <para>要注册的实现。</para></param>
    internal static void Register(ISparseContainerBridge bridge) => _registered = bridge ?? throw new ArgumentNullException(nameof(bridge));

    /// <summary>Gets the registered sparse-container implementation. <para>获取已注册的稀疏容器实现。</para></summary>
    /// <returns>The registered implementation. <para>已注册的实现。</para></returns>
    internal static ISparseContainerBridge Resolve() => _registered ?? throw new InvalidOperationException("No sparse-container bridge is registered.");
}
