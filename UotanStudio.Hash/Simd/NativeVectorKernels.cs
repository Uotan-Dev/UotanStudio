using System.Runtime.InteropServices;

namespace UotanStudio.Hash.Simd;

internal static unsafe class NativeVectorKernels
{
    private const int RiscVXorOffset = 0;
    private const int RiscVXorConstantOffset = 32;
    private const int RiscVSumOffset = 66;
    private const int RiscVXorFoldOffset = 136;
    private const int RiscVSumWords32Offset = 194;
    private const int RiscVAddBytesOffset = 244;
    private const int RiscVSubBytesOffset = 276;
    private const int RiscVAdler32Offset = 308;
    private const int RiscVGfMulXorOffset = 460;

    private const int LoongArchXor256Offset = 0;
    private const int LoongArchXorConstant256Offset = 44;
    private const int LoongArchSum256Offset = 84;
    private const int LoongArchXorFold256Offset = 304;
    private const int LoongArchXor128Offset = 496;
    private const int LoongArchXorConstant128Offset = 540;
    private const int LoongArchSum128Offset = 580;
    private const int LoongArchXorFold128Offset = 736;
    private const int LoongArchExtraSumWords32WideOffset = 0;
    private const int LoongArchExtraSumWords32NarrowOffset = 96;
    private const int LoongArchExtraAddWideOffset = 160;
    private const int LoongArchExtraSubWideOffset = 204;
    private const int LoongArchExtraAddNarrowOffset = 248;
    private const int LoongArchExtraSubNarrowOffset = 292;
    private const int LoongArchExtraAdlerWideOffset = 336;
    private const int LoongArchExtraAdlerNarrowOffset = 624;
    private const int LoongArchExtraGfWideOffset = 944;
    private const int LoongArchExtraGfNarrowOffset = 1028;

    private static readonly byte[] RiscVMachineCode =
    [
        0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x07, 0x84, 0x05, 0x02, 0x57, 0x00, 0x04, 0x2e,
        0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x06, 0x56, 0x40, 0x75, 0xf2, 0x82, 0x80,
        0xd7, 0x7e, 0x30, 0x0c, 0x57, 0xcc, 0x05, 0x5e, 0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02,
        0x57, 0x00, 0x0c, 0x2e, 0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x33, 0x06, 0x56, 0x40, 0x6d, 0xf6,
        0x82, 0x80, 0xd7, 0x7e, 0x30, 0x0d, 0x57, 0x38, 0x00, 0x5e, 0xd7, 0xf2, 0x15, 0x0c, 0x07, 0x00,
        0x05, 0x02, 0x57, 0x32, 0x00, 0x5e, 0x57, 0x24, 0x02, 0xc2, 0xd7, 0xfe, 0xa2, 0x0c, 0x57, 0x36,
        0x00, 0x5e, 0x57, 0x2c, 0x86, 0xc2, 0xd7, 0xfe, 0x32, 0x09, 0x57, 0x08, 0x0c, 0x03, 0x16, 0x95,
        0xb3, 0x85, 0x55, 0x40, 0xf9, 0xf9, 0xd7, 0x7e, 0x30, 0x0d, 0x57, 0x3c, 0x00, 0x5e, 0x57, 0x20,
        0x0c, 0x03, 0x57, 0x25, 0x00, 0x42, 0x82, 0x80, 0xd7, 0x7e, 0xb0, 0x0c, 0x57, 0x38, 0x00, 0x5e,
        0xd7, 0xf2, 0xb5, 0x08, 0x07, 0x50, 0x05, 0x02, 0x57, 0x08, 0x00, 0x2f, 0x13, 0x9e, 0x12, 0x00,
        0x72, 0x95, 0xb3, 0x85, 0x55, 0x40, 0xed, 0xf5, 0xd7, 0x7e, 0x80, 0x0c, 0x57, 0x3c, 0x00, 0x5e,
        0xd7, 0x7e, 0xb0, 0x0c, 0x57, 0x20, 0x0c, 0x0f, 0x57, 0x25, 0x00, 0x42, 0x42, 0x15, 0x41, 0x91,
        0x82, 0x80, 0xd7, 0x7e, 0x00, 0x0d, 0x57, 0x34, 0x00, 0x5e, 0xd7, 0xf2, 0x05, 0x09, 0x07, 0x60,
        0x05, 0x02, 0x57, 0x04, 0x80, 0x02, 0x13, 0x9e, 0x22, 0x00, 0x72, 0x95, 0xb3, 0x85, 0x55, 0x40,
        0xed, 0xf5, 0xd7, 0x7e, 0x00, 0x0d, 0x57, 0x38, 0x00, 0x5e, 0x57, 0x20, 0x88, 0x02, 0x57, 0x25,
        0x00, 0x42, 0x82, 0x80, 0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x07, 0x84, 0x05, 0x02,
        0x57, 0x00, 0x04, 0x02, 0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x06, 0x56, 0x40,
        0x75, 0xf2, 0x82, 0x80, 0xd7, 0x72, 0x36, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x07, 0x84, 0x05, 0x02,
        0x57, 0x00, 0x04, 0x0a, 0x27, 0x00, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x06, 0x56, 0x40,
        0x75, 0xf2, 0x82, 0x80, 0xd7, 0x7e, 0xa0, 0x0c, 0x57, 0x36, 0x00, 0x5e, 0xc9, 0xc5, 0x13, 0x0f,
        0x00, 0x02, 0xd7, 0x72, 0x1f, 0x0c, 0x07, 0x00, 0x05, 0x02, 0x57, 0x62, 0x00, 0xc2, 0xd7, 0x7e,
        0xaf, 0x0c, 0x57, 0x34, 0x00, 0x5e, 0x85, 0x4f, 0x57, 0x08, 0x46, 0xc6, 0xd7, 0x7e, 0x00, 0x0d,
        0x57, 0x23, 0x00, 0x43, 0xd7, 0x7e, 0xaf, 0x0c, 0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02,
        0x86, 0x0f, 0x57, 0x34, 0x00, 0x5e, 0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f,
        0x57, 0x34, 0x00, 0x5e, 0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f, 0x57, 0x34,
        0x00, 0x5e, 0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x86, 0x0f, 0x57, 0x34, 0x00, 0x5e,
        0x57, 0xc4, 0x4f, 0x3a, 0x57, 0x02, 0x44, 0x02, 0x57, 0x08, 0x46, 0xc6, 0xd7, 0x7e, 0x00, 0x0d,
        0xd7, 0x23, 0x00, 0x43, 0x13, 0x1e, 0x56, 0x00, 0x1e, 0x9e, 0xf2, 0x96, 0x1a, 0x96, 0x13, 0x05,
        0x05, 0x02, 0x81, 0x15, 0xbd, 0xfd, 0x10, 0xc3, 0x54, 0xc3, 0x82, 0x80, 0x31, 0xc3, 0x41, 0x4f,
        0xd7, 0x7e, 0x0f, 0x0c, 0x07, 0x08, 0x06, 0x02, 0x87, 0x88, 0x06, 0x02, 0xbd, 0x4f, 0xd7, 0x72,
        0x07, 0x0c, 0x07, 0x80, 0x05, 0x02, 0xd7, 0xc0, 0x0f, 0x26, 0x57, 0x31, 0x02, 0xa2, 0xd7, 0x81,
        0x00, 0x33, 0x57, 0x02, 0x11, 0x33, 0xd7, 0x01, 0x32, 0x2e, 0x07, 0x04, 0x05, 0x02, 0xd7, 0x01,
        0x34, 0x2e, 0xa7, 0x01, 0x05, 0x02, 0x16, 0x95, 0x96, 0x95, 0x33, 0x07, 0x57, 0x40, 0x61, 0xfb,
        0x82, 0x80,
    ];

    private static readonly byte[] LoongArchMachineCode =
    [
        0x14, 0x80, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0xa1, 0x00, 0x80, 0x2c,
        0x00, 0x04, 0x27, 0x75, 0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02,
        0xc6, 0x80, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0xa3, 0x00, 0x9f, 0x76,
        0x14, 0x80, 0xc0, 0x02, 0xd4, 0x1c, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0x00, 0x0c, 0x27, 0x75,
        0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xc6, 0x80, 0xff, 0x02, 0xff, 0xe7, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x0c, 0x00, 0x9f, 0x76, 0x08, 0x08, 0x9f, 0x76, 0x09, 0x08, 0x9f, 0x76,
        0x0a, 0x08, 0x9f, 0x76, 0x0b, 0x08, 0x9f, 0x76, 0x14, 0x80, 0xc0, 0x02, 0xb4, 0x3c, 0x00, 0x68,
        0x80, 0x00, 0x80, 0x2c, 0x82, 0x01, 0x1a, 0x75, 0x83, 0x01, 0x1c, 0x75, 0x84, 0x89, 0x1a, 0x75,
        0x85, 0x89, 0x1c, 0x75, 0x86, 0x8d, 0x1a, 0x75, 0x87, 0x8d, 0x1c, 0x75, 0x08, 0x11, 0x0b, 0x74,
        0x29, 0x15, 0x0b, 0x74, 0x4a, 0x19, 0x0b, 0x74, 0x6b, 0x1d, 0x0b, 0x74, 0x84, 0x80, 0xc0, 0x02,
        0xa5, 0x80, 0xff, 0x02, 0xff, 0xc7, 0xff, 0x53, 0x08, 0x29, 0x0b, 0x74, 0x29, 0x2d, 0x0b, 0x74,
        0x0c, 0xc1, 0xef, 0x76, 0x0d, 0xc5, 0xef, 0x76, 0x0e, 0xc9, 0xef, 0x76, 0x0f, 0xcd, 0xef, 0x76,
        0x10, 0xd1, 0xef, 0x76, 0x11, 0xd5, 0xef, 0x76, 0x12, 0xd9, 0xef, 0x76, 0x13, 0xdd, 0xef, 0x76,
        0x84, 0x35, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x84, 0x40, 0x10, 0x00,
        0x84, 0x44, 0x10, 0x00, 0x84, 0x48, 0x10, 0x00, 0x84, 0x4c, 0x10, 0x00, 0x2c, 0xc1, 0xef, 0x76,
        0x2d, 0xc5, 0xef, 0x76, 0x2e, 0xc9, 0xef, 0x76, 0x2f, 0xcd, 0xef, 0x76, 0x30, 0xd1, 0xef, 0x76,
        0x31, 0xd5, 0xef, 0x76, 0x32, 0xd9, 0xef, 0x76, 0x33, 0xdd, 0xef, 0x76, 0x84, 0x30, 0x10, 0x00,
        0x84, 0x34, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x84, 0x40, 0x10, 0x00,
        0x84, 0x44, 0x10, 0x00, 0x84, 0x48, 0x10, 0x00, 0x84, 0x4c, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x04, 0x04, 0x9f, 0x76, 0x14, 0x40, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c,
        0x84, 0x00, 0x27, 0x75, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0xc0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x8c, 0xc0, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0xa4, 0xb9, 0x15, 0x00,
        0x8c, 0xc4, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00,
        0x84, 0xb8, 0x15, 0x00, 0x8c, 0xc8, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00,
        0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xcc, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00,
        0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xd0, 0xef, 0x76,
        0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00,
        0x8c, 0xd4, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00,
        0x84, 0xb8, 0x15, 0x00, 0x8c, 0xd8, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00,
        0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xdc, 0xef, 0x76, 0x8d, 0x81, 0x6f, 0x00,
        0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x14, 0x40, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c, 0xa1, 0x00, 0x00, 0x2c,
        0x00, 0x04, 0x27, 0x71, 0x80, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0x40, 0xc0, 0x02,
        0xc6, 0xc0, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0xa3, 0x00, 0x9f, 0x72,
        0x14, 0x40, 0xc0, 0x02, 0xd4, 0x1c, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c, 0x00, 0x0c, 0x27, 0x71,
        0x80, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02, 0xc6, 0xc0, 0xff, 0x02, 0xff, 0xe7, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x0c, 0x00, 0x9f, 0x72, 0x08, 0x08, 0x9f, 0x72, 0x09, 0x08, 0x9f, 0x72,
        0x0a, 0x08, 0x9f, 0x72, 0x0b, 0x08, 0x9f, 0x72, 0x14, 0x40, 0xc0, 0x02, 0xb4, 0x3c, 0x00, 0x68,
        0x80, 0x00, 0x00, 0x2c, 0x82, 0x01, 0x1a, 0x71, 0x83, 0x01, 0x1c, 0x71, 0x84, 0x89, 0x1a, 0x71,
        0x85, 0x89, 0x1c, 0x71, 0x86, 0x8d, 0x1a, 0x71, 0x87, 0x8d, 0x1c, 0x71, 0x08, 0x11, 0x0b, 0x70,
        0x29, 0x15, 0x0b, 0x70, 0x4a, 0x19, 0x0b, 0x70, 0x6b, 0x1d, 0x0b, 0x70, 0x84, 0x40, 0xc0, 0x02,
        0xa5, 0xc0, 0xff, 0x02, 0xff, 0xc7, 0xff, 0x53, 0x08, 0x29, 0x0b, 0x70, 0x29, 0x2d, 0x0b, 0x70,
        0x0c, 0xe1, 0xef, 0x72, 0x0d, 0xe5, 0xef, 0x72, 0x0e, 0xe9, 0xef, 0x72, 0x0f, 0xed, 0xef, 0x72,
        0x84, 0x35, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x2c, 0xe1, 0xef, 0x72,
        0x2d, 0xe5, 0xef, 0x72, 0x2e, 0xe9, 0xef, 0x72, 0x2f, 0xed, 0xef, 0x72, 0x84, 0x30, 0x10, 0x00,
        0x84, 0x34, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x04, 0x04, 0x9f, 0x72, 0x14, 0x20, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c,
        0x84, 0x00, 0x27, 0x71, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0xe0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x8c, 0xe0, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0xa4, 0xb9, 0x15, 0x00,
        0x8c, 0xe4, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00,
        0x84, 0xb8, 0x15, 0x00, 0x8c, 0xe8, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00, 0x8e, 0xc1, 0x7f, 0x00,
        0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x8c, 0xec, 0xef, 0x72, 0x8d, 0x81, 0x6f, 0x00,
        0x8e, 0xc1, 0x7f, 0x00, 0x84, 0xb4, 0x15, 0x00, 0x84, 0xb8, 0x15, 0x00, 0x20, 0x00, 0x00, 0x4c,
    ];

    private static readonly byte[] LoongArchExtraMachineCode =
    [
        0x10, 0x08, 0x9f, 0x76, 0x14, 0x20, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c,
        0x10, 0x02, 0x0b, 0x74, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0xe0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x0c, 0xc2, 0xef, 0x76, 0x0d, 0xc6, 0xef, 0x76, 0x0e, 0xca, 0xef, 0x76, 0x0f, 0xce, 0xef, 0x76,
        0x10, 0xd2, 0xef, 0x76, 0x11, 0xd6, 0xef, 0x76, 0x12, 0xda, 0xef, 0x76, 0x13, 0xde, 0xef, 0x76,
        0x84, 0x35, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x84, 0x40, 0x10, 0x00,
        0x84, 0x44, 0x10, 0x00, 0x84, 0x48, 0x10, 0x00, 0x84, 0x4c, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x10, 0x08, 0x9f, 0x72, 0x14, 0x10, 0xc0, 0x02, 0xb4, 0x18, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c,
        0x10, 0x02, 0x0b, 0x70, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0xf0, 0xff, 0x02, 0xff, 0xeb, 0xff, 0x53,
        0x0c, 0xe2, 0xef, 0x72, 0x0d, 0xe6, 0xef, 0x72, 0x0e, 0xea, 0xef, 0x72, 0x0f, 0xee, 0xef, 0x72,
        0x84, 0x35, 0x10, 0x00, 0x84, 0x38, 0x10, 0x00, 0x84, 0x3c, 0x10, 0x00, 0x20, 0x00, 0x00, 0x4c,
        0x14, 0x80, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0xa1, 0x00, 0x80, 0x2c,
        0x00, 0x04, 0x0a, 0x74, 0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02,
        0xc6, 0x80, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0x14, 0x80, 0xc0, 0x02,
        0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x80, 0x2c, 0xa1, 0x00, 0x80, 0x2c, 0x00, 0x04, 0x0c, 0x74,
        0x80, 0x00, 0xc0, 0x2c, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02, 0xc6, 0x80, 0xff, 0x02,
        0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c, 0x14, 0x40, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68,
        0x80, 0x00, 0x00, 0x2c, 0xa1, 0x00, 0x00, 0x2c, 0x00, 0x04, 0x0a, 0x70, 0x80, 0x00, 0x40, 0x2c,
        0x84, 0x40, 0xc0, 0x02, 0xa5, 0x40, 0xc0, 0x02, 0xc6, 0xc0, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x14, 0x40, 0xc0, 0x02, 0xd4, 0x24, 0x00, 0x68, 0x80, 0x00, 0x00, 0x2c,
        0xa1, 0x00, 0x00, 0x2c, 0x00, 0x04, 0x0c, 0x70, 0x80, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02,
        0xa5, 0x40, 0xc0, 0x02, 0xc6, 0xc0, 0xff, 0x02, 0xff, 0xdf, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c,
        0x13, 0x00, 0x9f, 0x76, 0x10, 0x08, 0x9f, 0x76, 0x12, 0x08, 0x9f, 0x76, 0xa0, 0x08, 0x01, 0x40,
        0x14, 0x80, 0xc0, 0x02, 0xb4, 0x00, 0x01, 0x68, 0x80, 0x00, 0x80, 0x2c, 0x04, 0x01, 0x80, 0x2c,
        0x62, 0x02, 0x1a, 0x75, 0x63, 0x02, 0x1c, 0x75, 0x65, 0x12, 0x1a, 0x75, 0x66, 0x12, 0x1c, 0x75,
        0x47, 0x94, 0x84, 0x74, 0x68, 0x98, 0x84, 0x74, 0x69, 0x9e, 0x1a, 0x75, 0x6a, 0x9e, 0x1c, 0x75,
        0x6b, 0xa2, 0x1a, 0x75, 0x6c, 0xa2, 0x1c, 0x75, 0x10, 0x26, 0x0b, 0x74, 0x10, 0x2a, 0x0b, 0x74,
        0x10, 0x2e, 0x0b, 0x74, 0x10, 0x32, 0x0b, 0x74, 0x6d, 0x8a, 0x1a, 0x75, 0x6e, 0x8a, 0x1c, 0x75,
        0x6f, 0x8e, 0x1a, 0x75, 0x71, 0x8e, 0x1c, 0x75, 0x52, 0x36, 0x0b, 0x74, 0x52, 0x3a, 0x0b, 0x74,
        0x52, 0x3e, 0x0b, 0x74, 0x52, 0x46, 0x0b, 0x74, 0x0c, 0xc2, 0xef, 0x76, 0x0d, 0xc6, 0xef, 0x76,
        0x0e, 0xca, 0xef, 0x76, 0x0f, 0xce, 0xef, 0x76, 0x10, 0xd2, 0xef, 0x76, 0x11, 0xd6, 0xef, 0x76,
        0x12, 0xda, 0xef, 0x76, 0x13, 0xde, 0xef, 0x76, 0x8c, 0x35, 0x10, 0x00, 0x8c, 0x39, 0x10, 0x00,
        0x8c, 0x3d, 0x10, 0x00, 0x8c, 0x41, 0x10, 0x00, 0x8c, 0x45, 0x10, 0x00, 0x8c, 0x49, 0x10, 0x00,
        0x8c, 0x4d, 0x10, 0x00, 0x4d, 0xc2, 0xef, 0x76, 0x4e, 0xc6, 0xef, 0x76, 0x4f, 0xca, 0xef, 0x76,
        0x50, 0xce, 0xef, 0x76, 0x51, 0xd2, 0xef, 0x76, 0x52, 0xd6, 0xef, 0x76, 0x53, 0xda, 0xef, 0x76,
        0x54, 0xde, 0xef, 0x76, 0xad, 0x39, 0x10, 0x00, 0xad, 0x3d, 0x10, 0x00, 0xad, 0x41, 0x10, 0x00,
        0xad, 0x45, 0x10, 0x00, 0xad, 0x49, 0x10, 0x00, 0xad, 0x4d, 0x10, 0x00, 0xad, 0x51, 0x10, 0x00,
        0xd4, 0x14, 0x41, 0x00, 0x94, 0xb2, 0x10, 0x00, 0xe7, 0xd0, 0x10, 0x00, 0xc6, 0xb4, 0x10, 0x00,
        0x10, 0x08, 0x9f, 0x76, 0x12, 0x08, 0x9f, 0x76, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xff, 0x02,
        0xff, 0x03, 0xff, 0x53, 0x26, 0x01, 0x80, 0x29, 0x27, 0x11, 0x80, 0x29, 0x20, 0x00, 0x00, 0x4c,
        0x14, 0x00, 0x9f, 0x72, 0x10, 0x08, 0x9f, 0x72, 0x12, 0x08, 0x9f, 0x72, 0xa0, 0x28, 0x01, 0x40,
        0x14, 0x80, 0xc0, 0x02, 0xb4, 0x20, 0x01, 0x68, 0x80, 0x00, 0x00, 0x2c, 0x81, 0x40, 0x00, 0x2c,
        0x04, 0x01, 0x00, 0x2c, 0x05, 0x41, 0x00, 0x2c, 0x82, 0x02, 0x1a, 0x71, 0x83, 0x02, 0x1c, 0x71,
        0x86, 0x12, 0x1a, 0x71, 0x87, 0x12, 0x1c, 0x71, 0x48, 0x98, 0x84, 0x70, 0x69, 0x9c, 0x84, 0x70,
        0x8a, 0xa2, 0x1a, 0x71, 0x8b, 0xa2, 0x1c, 0x71, 0x8c, 0xa6, 0x1a, 0x71, 0x8d, 0xa6, 0x1c, 0x71,
        0x10, 0x2a, 0x0b, 0x70, 0x10, 0x2e, 0x0b, 0x70, 0x10, 0x32, 0x0b, 0x70, 0x10, 0x36, 0x0b, 0x70,
        0x8e, 0x8a, 0x1a, 0x71, 0x8f, 0x8a, 0x1c, 0x71, 0x91, 0x8e, 0x1a, 0x71, 0x93, 0x8e, 0x1c, 0x71,
        0x52, 0x3a, 0x0b, 0x70, 0x52, 0x3e, 0x0b, 0x70, 0x52, 0x46, 0x0b, 0x70, 0x52, 0x4e, 0x0b, 0x70,
        0x82, 0x06, 0x1a, 0x71, 0x83, 0x06, 0x1c, 0x71, 0x86, 0x16, 0x1a, 0x71, 0x87, 0x16, 0x1c, 0x71,
        0x48, 0x98, 0x84, 0x70, 0x69, 0x9c, 0x84, 0x70, 0x8a, 0xa2, 0x1a, 0x71, 0x8b, 0xa2, 0x1c, 0x71,
        0x8c, 0xa6, 0x1a, 0x71, 0x8d, 0xa6, 0x1c, 0x71, 0x10, 0x2a, 0x0b, 0x70, 0x10, 0x2e, 0x0b, 0x70,
        0x10, 0x32, 0x0b, 0x70, 0x10, 0x36, 0x0b, 0x70, 0x8e, 0x8a, 0x1a, 0x71, 0x8f, 0x8a, 0x1c, 0x71,
        0x91, 0x8e, 0x1a, 0x71, 0x93, 0x8e, 0x1c, 0x71, 0x52, 0x3a, 0x0b, 0x70, 0x52, 0x3e, 0x0b, 0x70,
        0x52, 0x46, 0x0b, 0x70, 0x52, 0x4e, 0x0b, 0x70, 0x0c, 0xe2, 0xef, 0x72, 0x0d, 0xe6, 0xef, 0x72,
        0x0e, 0xea, 0xef, 0x72, 0x0f, 0xee, 0xef, 0x72, 0x8c, 0x35, 0x10, 0x00, 0x8c, 0x39, 0x10, 0x00,
        0x8c, 0x3d, 0x10, 0x00, 0x4d, 0xe2, 0xef, 0x72, 0x4e, 0xe6, 0xef, 0x72, 0x4f, 0xea, 0xef, 0x72,
        0x50, 0xee, 0xef, 0x72, 0xad, 0x39, 0x10, 0x00, 0xad, 0x3d, 0x10, 0x00, 0xad, 0x41, 0x10, 0x00,
        0xd4, 0x14, 0x41, 0x00, 0x94, 0xb2, 0x10, 0x00, 0xe7, 0xd0, 0x10, 0x00, 0xc6, 0xb4, 0x10, 0x00,
        0x10, 0x08, 0x9f, 0x72, 0x12, 0x08, 0x9f, 0x72, 0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xff, 0x02,
        0xff, 0xe3, 0xfe, 0x53, 0x26, 0x01, 0x80, 0x29, 0x27, 0x11, 0x80, 0x29, 0x20, 0x00, 0x00, 0x4c,
        0x00, 0x51, 0x00, 0x40, 0xd0, 0x00, 0x80, 0x2c, 0xf1, 0x00, 0x80, 0x2c, 0x14, 0x3c, 0xc0, 0x02,
        0x85, 0x02, 0x9f, 0x76, 0x14, 0x80, 0xc0, 0x02, 0x14, 0x39, 0x00, 0x68, 0xa0, 0x00, 0x80, 0x2c,
        0x01, 0x14, 0x26, 0x75, 0x02, 0x30, 0x30, 0x77, 0x03, 0xc2, 0x60, 0x0d, 0x24, 0x46, 0x61, 0x0d,
        0x63, 0x10, 0x27, 0x75, 0x86, 0x00, 0x80, 0x2c, 0x63, 0x18, 0x27, 0x75, 0x83, 0x00, 0xc0, 0x2c,
        0x84, 0x80, 0xc0, 0x02, 0xa5, 0x80, 0xc0, 0x02, 0x08, 0x81, 0xff, 0x02, 0xff, 0xcb, 0xff, 0x53,
        0x20, 0x00, 0x00, 0x4c, 0x00, 0x51, 0x00, 0x40, 0xd0, 0x00, 0x00, 0x2c, 0xf1, 0x00, 0x00, 0x2c,
        0x14, 0x3c, 0xc0, 0x02, 0x85, 0x02, 0x9f, 0x72, 0x14, 0x40, 0xc0, 0x02, 0x14, 0x39, 0x00, 0x68,
        0xa0, 0x00, 0x00, 0x2c, 0x01, 0x14, 0x26, 0x71, 0x02, 0x30, 0x30, 0x73, 0x03, 0xc2, 0x50, 0x0d,
        0x24, 0x46, 0x51, 0x0d, 0x63, 0x10, 0x27, 0x71, 0x86, 0x00, 0x00, 0x2c, 0x63, 0x18, 0x27, 0x71,
        0x83, 0x00, 0x40, 0x2c, 0x84, 0x40, 0xc0, 0x02, 0xa5, 0x40, 0xc0, 0x02, 0x08, 0xc1, 0xff, 0x02,
        0xff, 0xcb, 0xff, 0x53, 0x20, 0x00, 0x00, 0x4c,
    ];

    private static readonly byte[] RiscVVectorWidthProbe = [0x57, 0x75, 0x30, 0x0c, 0x82, 0x80];

    private static readonly byte[] RiscVZbcMachineCode =
    [
        0x02, 0x16, 0x01, 0x92, 0xb7, 0xfe, 0x0a, 0x4d, 0x9b, 0x8e, 0xae, 0xa3, 0x37, 0x1f, 0xc1, 0x04,
        0x1b, 0x0f, 0x7f, 0xdb, 0xb7, 0x5f, 0x10, 0x00, 0x9b, 0x8f, 0x1f, 0xd1, 0xb2, 0x0f, 0x93, 0x8f,
        0xef, 0x1d, 0x95, 0xc9, 0x83, 0x32, 0x05, 0x00, 0x93, 0xd2, 0x82, 0x6b, 0x13, 0xd3, 0x02, 0x02,
        0x33, 0x43, 0xc3, 0x00, 0x33, 0x13, 0xd3, 0x0b, 0x93, 0x93, 0x02, 0x02, 0x33, 0x43, 0x73, 0x00,
        0xb3, 0x33, 0xf3, 0x0b, 0x33, 0x9e, 0xe3, 0x0b, 0x33, 0x46, 0xc3, 0x01, 0x02, 0x16, 0x01, 0x92,
        0x21, 0x05, 0xe1, 0x15, 0xf9, 0xf5, 0x1b, 0x05, 0x06, 0x00, 0x82, 0x80,
    ];

    private static bool _loongArchAttempted;
    private static bool _riscVAttempted;
    private static bool _riscVZbcAttempted;
    private static bool _loongArchReady;
    private static bool _loongArchWide;
    private static readonly byte[] LoongArchCopyMachineCode = Convert.FromBase64String(
        "FIDAAtQcAGigAIAsgADALISAwAKlgMACxoD/Av/n/1MgAABMFEDAAtQcAGigAAAsgABALIRAwAKlQMACxsD/Av/n/1MgAABM");

    private static bool _loongArchExtraReady;
    private static string? _loongArchExtraFailure;
    private static bool _loongArchCopyAttempted;
    private static bool _loongArchCopyReady;
    private static bool _loongArchCopyWide;
    private static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> _loongArchCopy;
    private static bool _riscVReady;
    private static bool _riscVZbcReady;
    private static int _riscVBlockBytes = 16;
    private static string? _activationFailure;
    private static string? _riscVZbcFailure;
    private static readonly Lock RiscVZbcLock = new();
    private static readonly Lock LoongArchCopyLock = new();

    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchXor256;
    internal static delegate* unmanaged[Cdecl]<byte*, byte, nuint, void> LoongArchXorConstant256;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint> LoongArchSum256;
    internal static delegate* unmanaged[Cdecl]<ushort*, nuint, ushort> LoongArchXorFold256;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchXor128;
    internal static delegate* unmanaged[Cdecl]<byte*, byte, nuint, void> LoongArchXorConstant128;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint> LoongArchSum128;
    internal static delegate* unmanaged[Cdecl]<ushort*, nuint, ushort> LoongArchXorFold128;
    internal static delegate* unmanaged[Cdecl]<uint*, nuint, uint> LoongArchSumWords32Wide;
    internal static delegate* unmanaged[Cdecl]<uint*, nuint, uint> LoongArchSumWords32Narrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchAddBytesWide;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchAddBytesNarrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchSubBytesWide;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> LoongArchSubBytesNarrow;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void> LoongArchAdler32Wide;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void> LoongArchAdler32Narrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void> LoongArchGfMulXorWide;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void> LoongArchGfMulXorNarrow;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> RiscVXor;
    internal static delegate* unmanaged[Cdecl]<byte*, byte, nuint, void> RiscVXorConstant;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint> RiscVSum;
    internal static delegate* unmanaged[Cdecl]<ushort*, nuint, ushort> RiscVXorFold;
    internal static delegate* unmanaged[Cdecl]<uint*, nuint, uint> RiscVSumWords32;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> RiscVAddBytes;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void> RiscVSubBytes;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, uint*, void> RiscVAdler32;
    internal static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void> RiscVGfMulXor;
    internal static delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint> RiscVZbcCrc32;

    internal static bool LoongArchReady => _loongArchReady;

    internal static bool LoongArchWide => _loongArchWide;

    internal static bool LoongArchExtraReady => _loongArchExtraReady;

    internal static string? LoongArchExtraFailure => _loongArchExtraFailure;

    internal static bool LoongArchCopyReady => Volatile.Read(ref _loongArchCopyReady);

    internal static bool LoongArchCopyWide => Volatile.Read(ref _loongArchCopyWide);

    internal static bool RiscVReady => _riscVReady;

    internal static int RiscVBlockBytes => _riscVBlockBytes;

    internal static string? ActivationFailure => _activationFailure;

    internal static bool RiscVZbcReady => Volatile.Read(ref _riscVZbcReady);

    internal static string? RiscVZbcFailure => Volatile.Read(ref _riscVZbcFailure);

    /// <summary>
    /// Emits and self-tests the LoongArch kernels once. When LASX is advertised the 256-bit pointer group is wired;
    /// when LSX is advertised the 128-bit group is wired as well, so an instruction-set ceiling below LASX still finds
    /// usable 128-bit kernels.
    /// <para>一次性发射并自测 LoongArch 内核。宣告 LASX 时装配 256 位指针组；宣告 LSX 时同时装配 128 位指针组，
    /// 使低于 LASX 的指令集上限仍能找到可用的 128 位内核。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the kernels are ready for dispatch.
    /// <para>内核可被分派使用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateLoongArch()
    {
        if (_loongArchAttempted)
        {
            return _loongArchReady;
        }

        _loongArchAttempted = true;
        if (!NativeCpuFeatures.TryGetLoongArchFeatures(out var lsx, out var lasx))
        {
            _activationFailure = "loongarch-hwcap-unavailable";
            return false;
        }

        if (!lsx && !lasx)
        {
            _activationFailure = "loongarch-vector-unsupported";
            return false;
        }

        _loongArchWide = lasx;
        if (!ExecutableCodePage.TryAllocate(LoongArchMachineCode, out var page))
        {
            _activationFailure = "loongarch-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        var basePointer = (byte*)page;
        if (lasx)
        {
            LoongArchXor256 = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + LoongArchXor256Offset);
            LoongArchXorConstant256 = (delegate* unmanaged[Cdecl]<byte*, byte, nuint, void>)(void*)(basePointer + LoongArchXorConstant256Offset);
            LoongArchSum256 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint>)(void*)(basePointer + LoongArchSum256Offset);
            LoongArchXorFold256 = (delegate* unmanaged[Cdecl]<ushort*, nuint, ushort>)(void*)(basePointer + LoongArchXorFold256Offset);
        }

        if (lsx)
        {
            LoongArchXor128 = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + LoongArchXor128Offset);
            LoongArchXorConstant128 = (delegate* unmanaged[Cdecl]<byte*, byte, nuint, void>)(void*)(basePointer + LoongArchXorConstant128Offset);
            LoongArchSum128 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint>)(void*)(basePointer + LoongArchSum128Offset);
            LoongArchXorFold128 = (delegate* unmanaged[Cdecl]<ushort*, nuint, ushort>)(void*)(basePointer + LoongArchXorFold128Offset);
        }

        string? selfTestFailure = null;
        if (lasx)
        {
            var wideFailure = RunLoongArchSelfTest(true);
            if (wideFailure is not null)
            {
                selfTestFailure = "lasx-" + wideFailure;
            }
        }

        if (lsx)
        {
            var narrowFailure = RunLoongArchSelfTest(false);
            if (narrowFailure is not null && selfTestFailure is null)
            {
                selfTestFailure = "lsx-" + narrowFailure;
            }
        }

        if (selfTestFailure is not null)
        {
            LoongArchXor256 = null;
            LoongArchXorConstant256 = null;
            LoongArchSum256 = null;
            LoongArchXorFold256 = null;
            LoongArchXor128 = null;
            LoongArchXorConstant128 = null;
            LoongArchSum128 = null;
            LoongArchXorFold128 = null;
            _activationFailure = "loongarch-selftest-failed:" + selfTestFailure;
            return false;
        }

        if (ExecutableCodePage.TryAllocate(LoongArchExtraMachineCode, out var extraPage))
        {
            var extraPointer = (byte*)extraPage;
            if (lasx)
            {
                LoongArchSumWords32Wide = (delegate* unmanaged[Cdecl]<uint*, nuint, uint>)(void*)(extraPointer + LoongArchExtraSumWords32WideOffset);
                LoongArchAddBytesWide = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraAddWideOffset);
                LoongArchSubBytesWide = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraSubWideOffset);
                LoongArchAdler32Wide = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void>)(void*)(extraPointer + LoongArchExtraAdlerWideOffset);
                LoongArchGfMulXorWide = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraGfWideOffset);
            }

            if (lsx)
            {
                LoongArchSumWords32Narrow = (delegate* unmanaged[Cdecl]<uint*, nuint, uint>)(void*)(extraPointer + LoongArchExtraSumWords32NarrowOffset);
                LoongArchAddBytesNarrow = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraAddNarrowOffset);
                LoongArchSubBytesNarrow = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraSubNarrowOffset);
                LoongArchAdler32Narrow = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, byte*, uint*, void>)(void*)(extraPointer + LoongArchExtraAdlerNarrowOffset);
                LoongArchGfMulXorNarrow = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void>)(void*)(extraPointer + LoongArchExtraGfNarrowOffset);
            }

            string? extraFailure = null;
            if (lasx)
            {
                var wideFailure = RunLoongArchExtraSelfTest(true);
                if (wideFailure is not null)
                {
                    extraFailure = "lasx-" + wideFailure;
                }
            }

            if (lsx)
            {
                var narrowFailure = RunLoongArchExtraSelfTest(false);
                if (narrowFailure is not null && extraFailure is null)
                {
                    extraFailure = "lsx-" + narrowFailure;
                }
            }

            if (extraFailure is null)
            {
                _loongArchExtraReady = true;
            }
            else
            {
                LoongArchSumWords32Wide = null;
                LoongArchSumWords32Narrow = null;
                LoongArchAddBytesWide = null;
                LoongArchAddBytesNarrow = null;
                LoongArchSubBytesWide = null;
                LoongArchSubBytesNarrow = null;
                LoongArchAdler32Wide = null;
                LoongArchAdler32Narrow = null;
                LoongArchGfMulXorWide = null;
                LoongArchGfMulXorNarrow = null;
                _loongArchExtraFailure = "loongarch-extra-selftest-failed:" + extraFailure;
            }
        }
        else
        {
            _loongArchExtraFailure = "loongarch-extra-emission-failed:" + ExecutableCodePage.LastFailure;
        }

        _activationFailure = null;
        _loongArchReady = true;
        return true;
    }

    /// <summary>
    /// Emits and self-tests the RISC-V kernels once, measuring the vector width through an emitted probe.
    /// <para>一次性发射并自测 RISC-V 内核，向量宽度经发射的探针实测。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the kernels are ready for dispatch.
    /// <para>内核可被分派使用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateRiscV()
    {
        if (_riscVAttempted)
        {
            return _riscVReady;
        }

        _riscVAttempted = true;
        if (!NativeCpuFeatures.TryGetRiscVVectorFlag(out var vector) || !vector)
        {
            _activationFailure = "riscv-hwcap-unavailable";
            return false;
        }

        if (!NativeCpuFeatures.TryGetRiscVCompressedSupport(out var compressed))
        {
            _activationFailure = "riscv-compressed-unavailable";
            return false;
        }

        if (!compressed)
        {
            _activationFailure = "riscv-compressed-unsupported";
            return false;
        }

        if (!ExecutableCodePage.TryAllocate(RiscVVectorWidthProbe, out var probePage))
        {
            _activationFailure = "riscv-probe-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        var probe = (delegate* unmanaged[Cdecl]<nuint>)(void*)probePage;
        var blockBytes = probe();
        if (blockBytes < 16)
        {
            _activationFailure = "riscv-vector-width-invalid:" + blockBytes;
            return false;
        }

        if (!ExecutableCodePage.TryAllocate(RiscVMachineCode, out var page))
        {
            _activationFailure = "riscv-emission-failed:" + ExecutableCodePage.LastFailure;
            return false;
        }

        var basePointer = (byte*)page;
        RiscVXor = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + RiscVXorOffset);
        RiscVXorConstant = (delegate* unmanaged[Cdecl]<byte*, byte, nuint, void>)(void*)(basePointer + RiscVXorConstantOffset);
        RiscVSum = (delegate* unmanaged[Cdecl]<byte*, nuint, uint>)(void*)(basePointer + RiscVSumOffset);
        RiscVXorFold = (delegate* unmanaged[Cdecl]<ushort*, nuint, ushort>)(void*)(basePointer + RiscVXorFoldOffset);
        RiscVSumWords32 = (delegate* unmanaged[Cdecl]<uint*, nuint, uint>)(void*)(basePointer + RiscVSumWords32Offset);
        RiscVAddBytes = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + RiscVAddBytesOffset);
        RiscVSubBytes = (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + RiscVSubBytesOffset);
        RiscVAdler32 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint, uint*, void>)(void*)(basePointer + RiscVAdler32Offset);
        RiscVGfMulXor = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nuint, void>)(void*)(basePointer + RiscVGfMulXorOffset);
        _riscVBlockBytes = (int)blockBytes;

        var selfTestFailure = RunRiscVSelfTest();
        if (selfTestFailure is not null)
        {
            RiscVXor = null;
            RiscVXorConstant = null;
            RiscVSum = null;
            RiscVXorFold = null;
            RiscVSumWords32 = null;
            RiscVAddBytes = null;
            RiscVSubBytes = null;
            RiscVAdler32 = null;
            RiscVGfMulXor = null;
            _activationFailure = "riscv-selftest-failed:" + selfTestFailure;
            return false;
        }

        _activationFailure = null;
        _riscVReady = true;
        return true;
    }

    /// <summary>
    /// Emits and self-tests the RISC-V Zbc Rockchip CRC-32 kernel once. It requires Zbc, Zbb and compressed
    /// instructions; any detection, emission or self-test failure leaves the pointer unset and the managed
    /// slice-by-8 path in charge.
    /// <para>一次性发射并自测 RISC-V Zbc Rockchip CRC-32 内核。它需要 Zbc、Zbb 与压缩指令支持；任何检测、发射或
    /// 自测失败都保持指针为空，由托管的 slice-by-8 路径继续负责。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the kernel is ready for dispatch.
    /// <para>内核可被分派使用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateRiscVZbc()
    {
        if (Volatile.Read(ref _riscVZbcReady))
        {
            return true;
        }

        if (Volatile.Read(ref _riscVZbcAttempted))
        {
            return false;
        }

        lock (RiscVZbcLock)
        {
            if (_riscVZbcAttempted)
            {
                return Volatile.Read(ref _riscVZbcReady);
            }

            Volatile.Write(ref _riscVZbcAttempted, true);
            if (!NativeCpuFeatures.TryGetRiscVZbcSupport(out var zbc, out var zbb) || !zbc || !zbb)
            {
                Volatile.Write(ref _riscVZbcFailure, "riscv-zbc-unsupported");
                return false;
            }

            if (!NativeCpuFeatures.TryGetRiscVCompressedSupport(out var compressed))
            {
                Volatile.Write(ref _riscVZbcFailure, "riscv-zbc-compressed-unavailable");
                return false;
            }

            if (!compressed)
            {
                Volatile.Write(ref _riscVZbcFailure, "riscv-zbc-compressed-unsupported");
                return false;
            }

            if (!ExecutableCodePage.TryAllocate(RiscVZbcMachineCode, out var page))
            {
                Volatile.Write(ref _riscVZbcFailure, "riscv-zbc-emission-failed:" + ExecutableCodePage.LastFailure);
                return false;
            }

            RiscVZbcCrc32 = (delegate* unmanaged[Cdecl]<byte*, nuint, uint, uint>)(void*)page;
            var selfTestFailure = RunRiscVZbcSelfTest();
            if (selfTestFailure is not null)
            {
                RiscVZbcCrc32 = null;
                Volatile.Write(ref _riscVZbcFailure, "riscv-zbc-selftest-failed:" + selfTestFailure);
                return false;
            }

            Volatile.Write(ref _riscVZbcFailure, null);
            Volatile.Write(ref _riscVZbcReady, true);
            return true;
        }
    }

    /// <summary>
    /// Compares the Zbc Rockchip CRC path against the managed slice-by-8 path across length boundaries and all
    /// eight-byte pointer alignments, including the head, body and tail slices.
    /// <para>在长度边界与全部 8 字节指针对齐上比对 Zbc Rockchip CRC 路径与托管 slice-by-8 路径，覆盖头、体、尾切片。</para>
    /// </summary>
    /// <returns><see langword="null"/> when every span matched, otherwise a short failure code.
    /// <para>全部区间一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunRiscVZbcSelfTest()
    {
        Span<byte> data = stackalloc byte[272 + 8];
        Fill(data, 29);
        foreach (var length in new[] { 256, 257, 263, 264, 271, 272 })
        {
            foreach (var offset in new[] { 0, 1, 2, 3, 4, 5, 6, 7 })
            {
                foreach (var seed in new[] { 0u, 0x8000_0000u, 0x7FFF_FFFFu, 0xFFFF_FFFFu })
                {
                    var slice = data.Slice(offset, length);
                    var expected = UotanStudio.Hash.RockchipCrc32.RockchipCrc32.ComputeScalar(slice, seed);
                    var actual = UotanStudio.Hash.RockchipCrc32.RockchipCrc32.ComputeRiscVZbc(slice, seed);
                    if (actual != expected)
                    {
                        return "rockchip-" + length + "-" + offset + "-" + seed.ToString("x8");
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Compares the LoongArch kernels of the active width against the local scalar implementation on
    /// deterministic patterns.
    /// <para>在确定性数据上把激活宽度的 LoongArch 内核与本地标量实现比对。</para>
    /// </summary>
    /// <param name="wide">Whether the 256-bit LASX pointers were wired.
    /// <para>是否接好 256 位 LASX 指针。</para></param>
    /// <returns><see langword="null"/> when every kernel matched the scalar baseline, otherwise a short failure code.
    /// <para>每个内核都与标量基准一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunLoongArchSelfTest(bool wide)
    {
        Span<byte> left = stackalloc byte[320 + 32];
        Span<byte> right = stackalloc byte[320 + 32];
        Span<byte> actual = stackalloc byte[320 + 32];
        Span<byte> expectedXor = stackalloc byte[320];
        Span<byte> expectedConstant = stackalloc byte[320];
        Fill(left, 37);
        Fill(right, 91);
        var width = wide ? 32 : 16;
        fixed (byte* leftBase = left)
        fixed (byte* rightBase = right)
        fixed (byte* actualBase = actual)
        {
            var alignOffset = (int)(((nuint)0 - (nuint)leftBase) & (nuint)(wide ? 31u : 15u));
            var leftAligned = left[alignOffset..];
            var rightAligned = right[alignOffset..];
            var actualAligned = actual[alignOffset..];
            fixed (byte* leftPointer = leftAligned)
            fixed (byte* rightPointer = rightAligned)
            fixed (byte* actualPointer = actualAligned)
            {
                foreach (var length in new[] { width, width * 4, 320 })
                {
                    for (var index = 0; index < length; index++)
                    {
                        expectedXor[index] = (byte)(leftAligned[index] ^ rightAligned[index]);
                        expectedConstant[index] = (byte)(expectedXor[index] ^ 0xA5);
                    }

                    leftAligned[..length].CopyTo(actualAligned);
                    if (wide)
                    {
                        LoongArchXor256(actualPointer, rightPointer, (nuint)length);
                    }
                    else
                    {
                        LoongArchXor128(actualPointer, rightPointer, (nuint)length);
                    }

                    if (!Matches(actualAligned, expectedXor, length))
                    {
                        return "xor-" + length;
                    }

                    if (wide)
                    {
                        LoongArchXorConstant256(actualPointer, 0xA5, (nuint)length);
                    }
                    else
                    {
                        LoongArchXorConstant128(actualPointer, 0xA5, (nuint)length);
                    }

                    if (!Matches(actualAligned, expectedConstant, length))
                    {
                        return "xor-const-" + length;
                    }
                }
            }
        }

        Span<byte> sumData = stackalloc byte[1024 + 32];
        Fill(sumData, 13);
        ulong expectedSum = 0;
        fixed (byte* sumBase = sumData)
        {
            var offset = (int)(((nuint)0 - (nuint)sumBase) & (nuint)(wide ? 31u : 15u));
            var aligned = sumData[offset..];
            aligned = aligned[..(aligned.Length / (wide ? 32 : 16) * (wide ? 32 : 16))];
            foreach (var value in aligned)
            {
                expectedSum += value;
            }

            fixed (byte* sumPointer = aligned)
            {
                var actualSum = wide
                    ? LoongArchSum256(sumPointer, (nuint)aligned.Length)
                    : LoongArchSum128(sumPointer, (nuint)aligned.Length);
                if (actualSum != (uint)expectedSum)
                {
                    return "sum:" + actualSum.ToString("x8") + ":" + ((uint)expectedSum).ToString("x8") + ":" + aligned.Length + ":" + (wide ? "w" : "n");
                }
            }
        }

        Span<ushort> words = stackalloc ushort[640 + 16];
        ushort expectedFold = 0;
        fixed (ushort* wordBase = words)
        {
            var wordOffset = (int)(((nuint)0 - (nuint)wordBase) & (nuint)(wide ? 31u : 15u));
            if ((wordOffset & 1) != 0)
            {
                wordOffset += 1;
            }

            var alignedWords = words[wordOffset..];
            alignedWords = alignedWords[..(alignedWords.Length / (wide ? 16 : 8) * (wide ? 16 : 8))];
            for (var index = 0; index < alignedWords.Length; index++)
            {
                alignedWords[index] = (ushort)(index * 37 + 11);
                expectedFold ^= alignedWords[index];
            }

            fixed (ushort* wordPointer = alignedWords)
            {
                var actualFold = wide
                    ? LoongArchXorFold256(wordPointer, (nuint)alignedWords.Length)
                    : LoongArchXorFold128(wordPointer, (nuint)alignedWords.Length);
                return actualFold == expectedFold ? null : "xor-fold";
            }
        }
    }

    /// <summary>
    /// Compares the additional LoongArch kernels (word sums, byte combine, Adler-32 and field multiply) against the
    /// local scalar implementation on deterministic patterns.
    /// <para>在确定性数据上把 LoongArch 内核（字和、字节加减、Adler-32 与域乘法）与本地标量实现比对。</para>
    /// </summary>
    /// <param name="wide">Whether the LASX pointers were wired.<para>是否接好 LASX 指针。</para></param>
    /// <returns><see langword="null"/> when every kernel matched the scalar baseline, otherwise a short failure code.
    /// <para>每个内核都与标量基准一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunLoongArchExtraSelfTest(bool wide)
    {
        var width = wide ? 32 : 16;
        Span<byte> scratch = stackalloc byte[1664];
        fixed (byte* scratchBase = scratch)
        {
            var align = (int)(((nuint)0 - (nuint)scratchBase) & (nuint)(width - 1));
            var left = scratch.Slice(align, 512);
            var right = scratch.Slice(align + 512, 512);
            var actual = scratch.Slice(align + 1024, 512);
            var tables = scratch.Slice(align + 1536, 64);
            Fill(left, 67);
            Fill(right, 103);

            var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(actual);
            var expectedWords = 0u;
            for (var index = 0; index < words.Length; index++)
            {
                words[index] = (uint)(index * 2654435761L + 17);
                expectedWords += words[index];
            }

            fixed (uint* wordPointer = words)
            {
                var sum = wide
                    ? LoongArchSumWords32Wide(wordPointer, (nuint)words.Length)
                    : LoongArchSumWords32Narrow(wordPointer, (nuint)words.Length);
                if (sum != expectedWords)
                {
                    return "sum-words32";
                }
            }

            for (var index = 0; index < actual.Length; index++)
            {
                left[index] = (byte)(index * 7 + 1);
                right[index] = (byte)(index * 13 + 9);
            }

            fixed (byte* leftPointer = left)
            fixed (byte* rightPointer = right)
            fixed (byte* actualPointer = actual)
            {
                left.CopyTo(actual);
                if (wide)
                {
                    LoongArchAddBytesWide(actualPointer, rightPointer, (nuint)actual.Length);
                }
                else
                {
                    LoongArchAddBytesNarrow(actualPointer, rightPointer, (nuint)actual.Length);
                }

                for (var index = 0; index < actual.Length; index++)
                {
                    if (actual[index] != (byte)(left[index] + right[index]))
                    {
                        return "add-bytes";
                    }
                }

                left.CopyTo(actual);
                if (wide)
                {
                    LoongArchSubBytesWide(actualPointer, rightPointer, (nuint)actual.Length);
                }
                else
                {
                    LoongArchSubBytesNarrow(actualPointer, rightPointer, (nuint)actual.Length);
                }

                for (var index = 0; index < actual.Length; index++)
                {
                    if (actual[index] != (byte)(left[index] - right[index]))
                    {
                        return "sub-bytes";
                    }
                }

                for (var index = 0; index < 32; index++)
                {
                    tables[index] = (byte)(32 - index);
                }

                uint scalarA = 1;
                uint scalarB = 0;
                for (var index = 0; index < 96; index++)
                {
                    scalarA += left[index];
                    scalarB += scalarA;
                }

                Span<uint> adlerOutput = stackalloc uint[2];
                fixed (byte* tablePointer = tables)
                fixed (uint* adlerPointer = adlerOutput)
                {
                    if (wide)
                    {
                        LoongArchAdler32Wide(leftPointer, 96, 1, 0, tablePointer, adlerPointer);
                    }
                    else
                    {
                        LoongArchAdler32Narrow(leftPointer, 96, 1, 0, tablePointer, adlerPointer);
                    }
                }

                if (adlerOutput[0] != scalarA || adlerOutput[1] != scalarB)
                {
                    return "adler32";
                }

                const byte coefficient = 0x1D;
                for (var index = 0; index < 16; index++)
                {
                    tables[index] = GfMultiply(coefficient, (byte)index);
                    tables[index + 16] = tables[index];
                    tables[index + 32] = GfMultiply(coefficient, (byte)(index << 4));
                    tables[index + 48] = tables[index + 32];
                }

                right.CopyTo(actual);
                var high = tables[32..];
                fixed (byte* lowPointer = tables)
                fixed (byte* highPointer = high)
                {
                    if (wide)
                    {
                        LoongArchGfMulXorWide(actualPointer, leftPointer, lowPointer, highPointer, (nuint)actual.Length);
                    }
                    else
                    {
                        LoongArchGfMulXorNarrow(actualPointer, leftPointer, lowPointer, highPointer, (nuint)actual.Length);
                    }
                }

                for (var index = 0; index < actual.Length; index++)
                {
                    if (actual[index] != (byte)(right[index] ^ GfMultiply(coefficient, left[index])))
                    {
                        return "gf-multiply";
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Compares the RISC-V kernels against the local scalar implementation on deterministic patterns.
    /// <para>在确定性数据上把 RISC-V 内核与本地标量实现比对。</para>
    /// </summary>
    /// <returns><see langword="null"/> when every kernel matched the scalar baseline, otherwise a short failure code.
    /// <para>每个内核都与标量基准一致时为 <see langword="null"/>，否则为简短失败码。</para></returns>
    private static string? RunRiscVSelfTest()
    {
        Span<byte> left = stackalloc byte[1024];
        Span<byte> right = stackalloc byte[1024];
        Span<byte> actual = stackalloc byte[1024];
        Span<byte> expected = stackalloc byte[1024];
        Fill(left, 37);
        Fill(right, 91);
        fixed (byte* actualPointer = actual)
        fixed (byte* rightPointer = right)
        {
            foreach (var length in new[] { 0, 1, 17, 129, 1024 })
            {
                for (var index = 0; index < length; index++)
                {
                    expected[index] = (byte)(left[index] ^ right[index]);
                }

                left.CopyTo(actual);
                RiscVXor(actualPointer, rightPointer, (nuint)length);
                if (!Matches(actual, expected, length))
                {
                    return "xor-" + length;
                }

                for (var index = 0; index < length; index++)
                {
                    expected[index] = (byte)(expected[index] ^ 0xA5);
                }

                RiscVXorConstant(actualPointer, 0xA5, (nuint)length);
                if (!Matches(actual, expected, length))
                {
                    return "xor-const-" + length;
                }

                for (var index = 0; index < length; index++)
                {
                    expected[index] = (byte)(left[index] + right[index]);
                }

                left.CopyTo(actual);
                RiscVAddBytes(actualPointer, rightPointer, (nuint)length);
                if (!Matches(actual, expected, length))
                {
                    return "add-bytes-" + length;
                }

                for (var index = 0; index < length; index++)
                {
                    expected[index] = (byte)(left[index] - right[index]);
                }

                left.CopyTo(actual);
                RiscVSubBytes(actualPointer, rightPointer, (nuint)length);
                if (!Matches(actual, expected, length))
                {
                    return "sub-bytes-" + length;
                }
            }
        }

        fixed (byte* sumPointer = right)
        {
            foreach (var length in new[] { 0, 1, 17, 129, 1024 })
            {
                var expectedSum = 0u;
                for (var index = 0; index < length; index++)
                {
                    expectedSum += right[index];
                }

                if (RiscVSum(sumPointer, (nuint)length) != expectedSum)
                {
                    return "sum-" + length;
                }
            }
        }

        Span<ushort> words = stackalloc ushort[1024];
        for (var index = 0; index < words.Length; index++)
        {
            words[index] = (ushort)(index * 37 + 11);
        }

        fixed (ushort* wordPointer = words)
        {
            foreach (var length in new[] { 0, 1, 17, 129, 1024 })
            {
                ushort expectedFold = 0;
                for (var index = 0; index < length; index++)
                {
                    expectedFold ^= words[index];
                }

                if (RiscVXorFold(wordPointer, (nuint)length) != expectedFold)
                {
                    return "xor-fold-" + length;
                }
            }

            var rawXorFold = (delegate* unmanaged[Cdecl]<ushort*, nuint, ulong>)RiscVXorFold;
            words[0] = 0x8000;
            if (RiscVXorFold(wordPointer, 1) != 0x8000 || rawXorFold(wordPointer, 1) != 0x8000UL)
            {
                return "xor-fold-high-8000";
            }

            words[0] = 0xFFE6;
            if (RiscVXorFold(wordPointer, 1) != 0xFFE6 || rawXorFold(wordPointer, 1) != 0xFFE6UL)
            {
                return "xor-fold-high-ffe6";
            }
        }

        Span<uint> words32 = stackalloc uint[1024];
        for (var index = 0; index < words32.Length; index++)
        {
            words32[index] = (uint)(index * 2654435761L + 17);
        }

        fixed (uint* words32Pointer = words32)
        {
            foreach (var length in new[] { 0, 1, 17, 129, 1024 })
            {
                var expectedWordsSum = 0u;
                for (var index = 0; index < length; index++)
                {
                    expectedWordsSum += words32[index];
                }

                if (RiscVSumWords32(words32Pointer, (nuint)length) != expectedWordsSum)
                {
                    return "sum-words32-" + length;
                }
            }
        }

        Span<byte> adlerData = stackalloc byte[128];
        Fill(adlerData, 59);
        Span<uint> adlerOutput = stackalloc uint[2];
        fixed (byte* adlerPointer = adlerData)
        fixed (uint* adlerOutPointer = adlerOutput)
        {
            foreach (var length in new[] { 32, 96, 128 })
            {
                uint scalarA = 1;
                uint scalarB = 0;
                for (var index = 0; index < length; index++)
                {
                    scalarA += adlerData[index];
                    scalarB += scalarA;
                }

                RiscVAdler32(adlerPointer, (nuint)length, 1, 0, adlerOutPointer);
                if (adlerOutput[0] != scalarA || adlerOutput[1] != scalarB)
                {
                    return "adler32-" + length;
                }
            }
        }

        const byte coefficient = 0x1D;
        Span<byte> lowTable = stackalloc byte[16];
        Span<byte> highTable = stackalloc byte[16];
        for (var index = 0; index < 16; index++)
        {
            lowTable[index] = GfMultiply(coefficient, (byte)index);
            highTable[index] = GfMultiply(coefficient, (byte)(index << 4));
        }

        Span<byte> gfSource = stackalloc byte[256];
        Span<byte> gfDestination = stackalloc byte[256];
        Span<byte> gfExpected = stackalloc byte[256];
        Fill(gfSource, 41);
        fixed (byte* gfSourcePointer = gfSource)
        fixed (byte* gfDestinationPointer = gfDestination)
        fixed (byte* lowPointer = lowTable)
        fixed (byte* highPointer = highTable)
        {
            foreach (var length in new[] { 0, 1, 17, 129, 256 })
            {
                Fill(gfDestination, 83);
                for (var index = 0; index < length; index++)
                {
                    gfExpected[index] = (byte)(gfDestination[index] ^ GfMultiply(coefficient, gfSource[index]));
                }

                RiscVGfMulXor(gfDestinationPointer, gfSourcePointer, lowPointer, highPointer, (nuint)length);
                if (!Matches(gfDestination, gfExpected, length))
                {
                    return "gf-multiply-" + length;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Emits and self-tests the LoongArch non-overlapping byte-copy kernel once.
    /// <para>一次性发射并自测 LoongArch 非重叠字节复制内核。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the copy kernel is ready. <para>复制内核可用时为 <see langword="true"/>。</para></returns>
    internal static bool TryActivateLoongArchCopy()
    {
        if (Volatile.Read(ref _loongArchCopyReady))
        {
            return true;
        }

        if (Volatile.Read(ref _loongArchCopyAttempted))
        {
            return false;
        }

        lock (LoongArchCopyLock)
        {
            if (_loongArchCopyAttempted)
            {
                return Volatile.Read(ref _loongArchCopyReady);
            }

            Volatile.Write(ref _loongArchCopyAttempted, true);
            if (RuntimeInformation.ProcessArchitecture != Architecture.LoongArch64
                || !NativeCpuFeatures.TryGetLoongArchFeatures(out var lsx, out var lasx)
                || (!lsx && !lasx)
                || !ExecutableCodePage.TryAllocate(LoongArchCopyMachineCode, out var page))
            {
                return false;
            }

            var copyWide = lasx;
            var basePointer = (byte*)page;
            var width = copyWide ? 32 : 16;
            var copy = copyWide
                ? (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)basePointer
                : (delegate* unmanaged[Cdecl]<byte*, byte*, nuint, void>)(void*)(basePointer + 36);
            Span<byte> source = stackalloc byte[width * 4 + width];
            Span<byte> destination = stackalloc byte[width * 4 + width];
            Fill(source, 41);
            destination.Fill(0xA5);
            fixed (byte* sourceBase = source)
            fixed (byte* destinationBase = destination)
            {
                var sourceOffset = (int)(((nuint)0 - (nuint)sourceBase) & (nuint)(width - 1));
                var destinationOffset = (int)(((nuint)0 - (nuint)destinationBase) & (nuint)(width - 1));
                var sourceAligned = source[sourceOffset..];
                var destinationAligned = destination[destinationOffset..];
                fixed (byte* sourcePointer = sourceAligned)
                fixed (byte* destinationPointer = destinationAligned)
                {
                    copy(destinationPointer, sourcePointer, (nuint)(width * 4));
                }

                if (!sourceAligned[..(width * 4)].SequenceEqual(destinationAligned[..(width * 4)]))
                {
                    return false;
                }
            }

            _loongArchCopy = copy;
            Volatile.Write(ref _loongArchCopyWide, copyWide);
            Volatile.Write(ref _loongArchCopyReady, true);
            return true;
        }
    }

    /// <summary>
    /// Copies non-overlapping bytes with the active LoongArch kernel when alignment permits, otherwise using the scalar copy.
    /// <para>在对齐条件允许时使用当前 LoongArch 内核复制非重叠字节，否则使用标量复制。</para>
    /// </summary>
    /// <param name="destination">Destination span. <para>目标区间。</para></param>
    /// <param name="source">Non-overlapping source span of equal length. <para>等长且不重叠的源区间。</para></param>
    internal static unsafe void CopyLoongArch(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (destination.Length != source.Length || destination.IsEmpty)
        {
            source.CopyTo(destination);
            return;
        }

        var width = Volatile.Read(ref _loongArchCopyWide) ? 32 : 16;
        fixed (byte* destinationBase = destination)
        fixed (byte* sourceBase = source)
        {
            var mask = (nuint)(width - 1);
            if ((((nuint)destinationBase ^ (nuint)sourceBase) & mask) != 0)
            {
                source.CopyTo(destination);
                return;
            }

            var head = (int)(((nuint)0 - (nuint)destinationBase) & mask);
            if (head > destination.Length)
            {
                source.CopyTo(destination);
                return;
            }

            source[..head].CopyTo(destination);
            var middle = (destination.Length - head) / width * width;
            if (middle > 0)
            {
                _loongArchCopy(destinationBase + head, sourceBase + head, (nuint)middle);
            }
            source[(head + middle)..].CopyTo(destination[(head + middle)..]);
        }
    }

    private static byte GfMultiply(byte left, byte right)
    {
        var product = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            if ((right & 1) != 0)
            {
                product ^= left;
            }

            var carry = left & 0x80;
            left <<= 1;
            if (carry != 0)
            {
                left ^= 0x1D;
            }

            right >>= 1;
        }

        return (byte)product;
    }

    private static void Fill(Span<byte> data, byte seed)
    {
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)(seed + index * 31);
        }
    }

    private static bool Matches(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected, int length)
    {
        for (var index = 0; index < length; index++)
        {
            if (actual[index] != expected[index])
            {
                return false;
            }
        }

        return true;
    }
}