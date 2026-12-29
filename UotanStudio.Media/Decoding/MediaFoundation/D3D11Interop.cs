using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace UotanStudio.Media.Decoding.MediaFoundation;

[SupportedOSPlatform("windows")]
internal static unsafe partial class D3D11Interop
{
    private const string D3D11 = "d3d11.dll";

    /// <summary>
    /// IID_ID3D11VideoDevice.
    /// <para>视频设备接口标识：IID_ID3D11VideoDevice。</para>
    /// </summary>
    public static readonly Guid IidVideoDevice = new("10EC4D5B-975A-4689-B9E4-D0AAC30FE333");

    /// <summary>
    /// IID_ID3D11VideoContext.
    /// <para>视频上下文接口标识：IID_ID3D11VideoContext。</para>
    /// </summary>
    public static readonly Guid IidVideoContext = new("61F21C45-3C0E-4A74-9CEA-67100D9AD5E4");

    /// <summary>
    /// IID_ID3D11Texture2D.
    /// <para>二维纹理接口标识：IID_ID3D11Texture2D。</para>
    /// </summary>
    public static readonly Guid IidTexture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    /// <summary>
    /// IID_ID3D11Multithread (d3d11_4.h).
    /// <para>多线程保护接口标识：IID_ID3D11Multithread（d3d11_4.h）。</para>
    /// </summary>
    public static readonly Guid IidMultithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");

    /// <summary>
    /// IID_IMFDXGIBuffer.
    /// <para>媒体图形缓冲区接口标识：IID_IMFDXGIBuffer。</para>
    /// </summary>
    public static readonly Guid IidDxgiBuffer = new("E7174CFA-1C9E-48B1-8866-626226BFC258");

    /// <summary>
    /// D3D11_CREATE_DEVICE_VIDEO_SUPPORT.
    /// <para>视频支持设备创建标志：D3D11_CREATE_DEVICE_VIDEO_SUPPORT。</para>
    /// </summary>
    public const uint CreateDeviceVideoSupport = 0x800;

    /// <summary>
    /// D3D11_CREATE_DEVICE_BGRA_SUPPORT.
    /// <para>BGRA 支持设备创建标志：D3D11_CREATE_DEVICE_BGRA_SUPPORT。</para>
    /// </summary>
    public const uint CreateDeviceBgraSupport = 0x20;

    /// <summary>
    /// D3D_DRIVER_TYPE_HARDWARE (d3dcommon.h: UNKNOWN + 1).
    /// <para>硬件驱动类型：D3D_DRIVER_TYPE_HARDWARE（d3dcommon.h：UNKNOWN + 1）。</para>
    /// </summary>
    public const uint DriverTypeHardware = 1;

    /// <summary>
    /// D3D_DRIVER_TYPE_UNKNOWN; required when a device is created on an explicit adapter.
    /// <para>D3D_DRIVER_TYPE_UNKNOWN；在显式指定的适配器上创建设备时必须使用。</para>
    /// </summary>
    public const uint DriverTypeUnknown = 0;

    /// <summary>
    /// D3D11_SDK_VERSION.
    /// <para>设备创建所需的 SDK 版本：D3D11_SDK_VERSION。</para>
    /// </summary>
    public const uint SdkVersion = 7;

    /// <summary>
    /// D3D11_USAGE_DEFAULT.
    /// <para>默认资源用途：D3D11_USAGE_DEFAULT。</para>
    /// </summary>
    public const uint UsageDefault = 0;

    /// <summary>
    /// D3D11_USAGE_STAGING.
    /// <para>暂存资源用途：D3D11_USAGE_STAGING。</para>
    /// </summary>
    public const uint UsageStaging = 3;

    /// <summary>
    /// D3D11_BIND_DECODER.
    /// <para>解码器绑定标志：D3D11_BIND_DECODER。</para>
    /// </summary>
    public const uint BindDecoder = 0x200;

    /// <summary>
    /// D3D11_BIND_RENDER_TARGET.
    /// <para>渲染目标绑定标志：D3D11_BIND_RENDER_TARGET。</para>
    /// </summary>
    public const uint BindRenderTarget = 0x20;

    /// <summary>
    /// D3D11_BIND_SHADER_RESOURCE.
    /// <para>着色器资源绑定标志：D3D11_BIND_SHADER_RESOURCE。</para>
    /// </summary>
    public const uint BindShaderResource = 0x8;

    /// <summary>
    /// D3D11_CPU_ACCESS_READ.
    /// <para>CPU 读取权限：D3D11_CPU_ACCESS_READ。</para>
    /// </summary>
    public const uint CpuAccessRead = 0x20000;

    /// <summary>
    /// D3D11_CPU_ACCESS_WRITE.
    /// <para>CPU 写入权限：D3D11_CPU_ACCESS_WRITE。</para>
    /// </summary>
    public const uint CpuAccessWrite = 0x10000;

    /// <summary>
    /// D3D11_CPU_ACCESS_READ | D3D11_CPU_ACCESS_WRITE (staging combination).
    /// <para>D3D11_CPU_ACCESS_READ | D3D11_CPU_ACCESS_WRITE（staging 组合）。</para>
    /// </summary>
    public const uint CpuAccessReadWrite = 0x30000;

    /// <summary>
    /// D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE.
    /// <para>逐行扫描帧格式：D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE。</para>
    /// </summary>
    public const uint VideoFrameFormatProgressive = 0;

    /// <summary>
    /// D3D11_VPIV_DIMENSION_TEXTURE2D.
    /// <para>二维纹理输入视图维度：D3D11_VPIV_DIMENSION_TEXTURE2D。</para>
    /// </summary>
    public const uint VpivDimensionTexture2D = 1;

    /// <summary>
    /// D3D11_VPOV_DIMENSION_TEXTURE2D.
    /// <para>二维纹理输出视图维度：D3D11_VPOV_DIMENSION_TEXTURE2D。</para>
    /// </summary>
    public const uint VpovDimensionTexture2D = 1;

    /// <summary>
    /// DXGI_FORMAT_NV12.
    /// <para>NV12 像素格式：DXGI_FORMAT_NV12。</para>
    /// </summary>
    public const uint DxgiFormatNv12 = 103;

    /// <summary>
    /// DXGI_FORMAT_B8G8R8A8_UNORM.
    /// <para>BGRA 八位归一化像素格式：DXGI_FORMAT_B8G8R8A8_UNORM。</para>
    /// </summary>
    public const uint DxgiFormatB8G8R8A8 = 87;

    /// <summary>
    /// DXGI_FORMAT_R8_UNORM.
    /// <para>单通道八位归一化像素格式：DXGI_FORMAT_R8_UNORM。</para>
    /// </summary>
    public const uint DxgiFormatR8 = 61;

    /// <summary>
    /// MF_E_NO_EVENTS_AVAILABLE (mferror.h).
    /// <para>无可用事件错误码：MF_E_NO_EVENTS_AVAILABLE（mferror.h）。</para>
    /// </summary>
    public const int MfENoEventsAvailable = unchecked((int)0xC00D3E80);

    /// <summary>
    /// METransformNeedInput (mfobjects.h: 600 + 1).
    /// <para>转换器需要输入的事件：METransformNeedInput（mfobjects.h：600 + 1）。</para>
    /// </summary>
    public const uint MeTransformNeedInput = 601;

    /// <summary>
    /// METransformHaveOutput.
    /// <para>转换器有输出的事件：METransformHaveOutput。</para>
    /// </summary>
    public const uint MeTransformHaveOutput = 602;

    /// <summary>
    /// METransformDrainComplete.
    /// <para>转换器排空完成事件：METransformDrainComplete。</para>
    /// </summary>
    public const uint MeTransformDrainComplete = 603;

    [LibraryImport(D3D11)]
    public static partial int D3D11CreateDevice(
        nint pAdapter,
        uint driverType,
        nint software,
        uint flags,
        nint pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out nint ppDevice,
        out uint pFeatureLevel,
        out nint ppImmediateContext);

    [StructLayout(LayoutKind.Sequential)]
    public struct Texture2DDesc
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleDescCount;
        public uint SampleDescQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MappedSubresource
    {
        public nint pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VideoProcessorInputViewDesc
    {
        public uint FourCC;
        public uint ViewDimension;
        public uint Texture2DMipSlice;
        public uint Texture2DArraySlice;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VideoProcessorOutputViewDesc
    {
        public uint ViewDimension;
        public uint Texture2DMipSlice;
        public uint FirstArraySlice;
        public uint ArraySize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VideoProcessorStream
    {
        public int Enable;
        public int OutputIndex;
        public int InputFrameOrField;
        public int PastFrames;
        public int FutureFrames;
        public nint PastFramesPtr;
        public nint InputFramePtr;
        public nint FutureFramesPtr;
        public nint PastFramesRightPtr;
        public nint InputFrameRightPtr;
        public nint FutureFramesRightPtr;
    }
}