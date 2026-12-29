using System.Runtime.InteropServices;
using System.Text;

namespace UotanStudio.Comm.Transports.Usb.Drivers;

internal static unsafe partial class WinUsbTakeoverNativeMethods
{
    internal const uint CertStoreProvSystem = 10;
    internal const uint CertSystemStoreLocalMachine = 0x00020000;
    internal const uint CertSystemStoreCurrentUser = 0x00010000;
    internal const uint X509AsnEncoding = 0x00010001;
    internal const uint CertX500NameStr = 0x00040000;
    internal const uint CertStoreAddReplaceExisting = 3;
    internal const uint CertFindSubjectName = 0x00020007;
    internal const uint CertFriendlyNamePropId = 9;

    internal const uint CryptMachineKeyset = 0x00000020;
    internal const uint CryptSilent = 0x00000040;
    internal const uint CryptNewKeyset = 0x00000008;
    internal const uint CryptDeleteKeyset = 0x00000010;
    internal const uint CryptVerifyContext = 0xF0000000;
    internal const uint ProvRsaFull = 1;
    internal const uint AtSignature = 2;
    internal const uint CryptExportable = 0x00000001;
    internal const uint KeySize2048 = 2048 << 16;

    internal const uint CalgSha256 = 0x0000800c;

    internal const uint CryptCatOpenCreateNew = 0x00000001;
    internal const uint CryptCatAttrAuthenticated = 0x10000000;
    internal const uint CryptCatAttrNameAscii = 0x00000001;
    internal const uint CryptCatAttrDataAscii = 0x00010000;
    internal const uint CryptCatMemberVersion = 0x200;
    internal const uint SpcFileLinkChoice = 1;
    internal const int Sha1HashLength = 20;

    internal const uint SignerSubjectFile = 1;
    internal const uint SignerCertStore = 2;
    internal const uint SignerCertPolicyChain = 2;
    internal const uint SignerNoAttr = 0;

    internal const string SpcCabDataObjId = "1.3.6.1.4.1.311.2.1.25";
    internal const string Sha1ObjId = "1.3.14.3.2.26";
    internal const string EnhancedKeyUsageObjId = "2.5.29.37";
    internal const string CodeSigningUsageObjId = "1.3.6.1.5.5.7.3.3";
    internal const string Sha256WithRsaObjId = "1.2.840.113549.1.1.11";
    internal const string CatOperatingSystemAttribute = "7_X86,7_X64,8_X86,8_X64,8_ARM,10_X86,10_X64,10_ARM";

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpcIndirectData
    {
        internal CryptAttributeTypeValue Data;
        internal CryptAlgorithmIdentifier DigestAlgorithm;
        internal CryptDataBlob Digest;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CryptAttributeTypeValue
    {
        internal IntPtr ObjectId;
        internal CryptDataBlob Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CryptAlgorithmIdentifier
    {
        internal IntPtr ObjectId;
        internal CryptDataBlob Parameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CryptDataBlob
    {
        internal uint Length;
        internal IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CryptKeyProvInfo
    {
        internal IntPtr ContainerName;
        internal IntPtr ProviderName;
        internal uint ProviderType;
        internal uint Flags;
        internal uint ParameterCount;
        internal IntPtr Parameters;
        internal uint KeySpec;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CertExtension
    {
        internal IntPtr ObjectId;
        internal int Critical;
        internal CryptDataBlob Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CertExtensions
    {
        internal uint Count;
        internal IntPtr Extensions;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CertEnhKeyUsage
    {
        internal uint Count;
        internal IntPtr Usages;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpcLink
    {
        internal uint LinkChoice;
        internal IntPtr Url;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SignerFileInfo
    {
        internal uint Size;
        internal IntPtr FileName;
        internal IntPtr File;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SignerSubjectInfo
    {
        internal uint Size;
        internal IntPtr Index;
        internal uint SubjectChoice;
        internal IntPtr Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SignerCertStoreInfo
    {
        internal uint Size;
        internal IntPtr SigningCert;
        internal uint CertPolicy;
        internal IntPtr CertStore;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SignerCert
    {
        internal uint Size;
        internal uint CertChoice;
        internal IntPtr CertInfo;
        internal IntPtr Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SignerSignatureInfo
    {
        internal uint Size;
        internal uint HashAlgorithm;
        internal uint AttributeChoice;
        internal IntPtr Attribute;
        internal IntPtr Authenticated;
        internal IntPtr Unauthenticated;
    }

    /// <summary>
    /// Acquires one CSP context. The provider calls of this class are exported by <c>advapi32</c>, not by
    /// <c>crypt32</c>, which only carries the certificate and catalog APIs here.
    /// <para>获取一个 CSP 上下文。本类的加密提供者调用由 <c>advapi32</c> 导出，<c>crypt32</c> 只提供这里的
    /// 证书与编录 API。</para>
    /// </summary>
    [LibraryImport("advapi32.dll", SetLastError = true, EntryPoint = "CryptAcquireContextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptAcquireContext(out IntPtr provider, IntPtr container, IntPtr providerName,
        uint providerType, uint flags);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptGenKey(IntPtr provider, uint algorithm, uint flags, out IntPtr key);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptDestroyKey(IntPtr key);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptReleaseContext(IntPtr provider, uint flags);

    [LibraryImport("crypt32.dll", SetLastError = true, EntryPoint = "CertStrToNameW",
        StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertStrToName(uint encoding, string name, uint stringType, IntPtr reserved,
        byte* encoded, ref uint encodedSize, IntPtr error);

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptEncodeObject(uint encoding, string structureType, void* structure,
        byte* encoded, ref uint encodedSize);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    internal static partial IntPtr CertCreateSelfSignCertificate(IntPtr provider, CryptDataBlob* subject,
        uint flags, CryptKeyProvInfo* keyProvInfo, CryptAlgorithmIdentifier* signatureAlgorithm,
        void* startTime, void* endTime, CertExtensions* extensions);

    [LibraryImport("crypt32.dll", SetLastError = true, EntryPoint = "CertOpenStore")]
    internal static partial IntPtr CertOpenStore(IntPtr storeProvider, uint encoding, IntPtr provider, uint flags,
        IntPtr parameter);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertAddCertificateContextToStore(IntPtr store, IntPtr certificate, uint disposition,
        IntPtr storeContext);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertAddEncodedCertificateToStore(IntPtr store, uint encoding, byte* encoded,
        uint encodedSize, uint disposition, out IntPtr storeContext);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertSetCertificateContextProperty(IntPtr certificate, uint propertyId, uint flags,
        CryptDataBlob* data);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    internal static partial IntPtr CertFindCertificateInStore(IntPtr store, uint encoding, uint findFlags,
        uint findType, CryptDataBlob* findParameter, IntPtr previous);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertDeleteCertificateFromStore(IntPtr certificate);

    [LibraryImport("crypt32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertFreeCertificateContext(IntPtr certificate);

    [LibraryImport("crypt32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertCloseStore(IntPtr store, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true, EntryPoint = "CryptCATOpen")]
    internal static partial IntPtr CryptCatOpen(IntPtr catalogFile, uint openFlags, IntPtr provider,
        uint publicVersion, uint encoding);

    [LibraryImport("wintrust.dll", SetLastError = true, EntryPoint = "CryptCATPutCatAttrInfo")]
    internal static partial IntPtr CryptCatPutCatAttribute(IntPtr catalog, IntPtr referenceTag, uint attributeType,
        uint size, byte* data);

    [LibraryImport("wintrust.dll", SetLastError = true, EntryPoint = "CryptCATPutMemberInfo")]
    internal static partial IntPtr CryptCatPutMember(IntPtr catalog, IntPtr fileName, IntPtr referenceTag,
        Guid* subjectType, uint version, uint size, byte* data);

    [LibraryImport("wintrust.dll", SetLastError = true, EntryPoint = "CryptCATPutAttrInfo")]
    internal static partial IntPtr CryptCatPutMemberAttribute(IntPtr catalog, IntPtr member, IntPtr referenceTag,
        uint attributeType, uint size, byte* data);

    [LibraryImport("wintrust.dll", SetLastError = true, EntryPoint = "CryptCATPersistStore")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptCatPersistStore(IntPtr catalog);

    [LibraryImport("wintrust.dll", SetLastError = true, EntryPoint = "CryptCATClose")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptCatClose(IntPtr catalog);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptCATAdminCalcHashFromFileHandle(IntPtr file, ref uint hashSize, byte* hash,
        uint flags);

    [LibraryImport("mssign32.dll", SetLastError = true, EntryPoint = "SignerSignEx")]
    internal static partial int SignerSignEx(uint flags, SignerSubjectInfo* subject, SignerCert* certificate,
        SignerSignatureInfo* signature, IntPtr provider, IntPtr timestampUrl, IntPtr request, IntPtr sipData,
        out IntPtr signerContext);

    [LibraryImport("mssign32.dll", SetLastError = true)]
    internal static partial int SignerFreeSignerContext(IntPtr signerContext);

    /// <summary>
    /// Encodes one UTF-16 string as a null-terminated unmanaged block the caller must free.
    /// <para>把一个 UTF-16 字符串编码为调用方必须释放的、以 null 结尾的非托管块。</para>
    /// </summary>
    /// <param name="value">The string to encode.<para>要编码的字符串。</para></param>
    /// <returns>The unmanaged pointer, or <see cref="IntPtr.Zero"/> for a null input.
    /// <para>非托管指针；输入为 null 时为 <see cref="IntPtr.Zero"/>。</para></returns>
    internal static IntPtr AllocateUnicode(string? value)
        => value is null ? IntPtr.Zero : Marshal.StringToHGlobalUni(value);

    /// <summary>
    /// Opens a system certificate store by location and name. The system-store provider is the <c>_W</c>
    /// variant, so the name must be a Unicode buffer; an ANSI buffer opens an empty store instead of the
    /// named one.
    /// <para>按位置与名称打开系统证书存储。系统存储提供者是 <c>_W</c> 变体，名称必须是 Unicode 缓冲区；
    /// 传 ANSI 缓冲区会打开一个空存储而不是指定的存储。</para>
    /// </summary>
    /// <param name="location">The store location, for example <see cref="CertSystemStoreLocalMachine"/>.
    /// <para>存储位置，例如 <see cref="CertSystemStoreLocalMachine"/>。</para></param>
    /// <param name="storeName">The store name, for example <c>Root</c>.<para>存储名，例如 <c>Root</c>。</para></param>
    /// <returns>The store handle, or <see cref="IntPtr.Zero"/> on failure.
    /// <para>存储句柄；失败时为 <see cref="IntPtr.Zero"/>。</para></returns>
    internal static IntPtr OpenStore(uint location, string storeName)
    {
        var name = AllocateUnicode(storeName);
        try
        {
            return CertOpenStore((nint)CertStoreProvSystem, X509AsnEncoding, IntPtr.Zero, location, name);
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    /// <summary>
    /// Formats the last Win32 error as a human-readable message.
    /// <para>把最近的 Win32 错误格式化为可读消息。</para>
    /// </summary>
    /// <param name="prefix">Optional context prepended to the message.<para>可选的上下文前缀。</para></param>
    /// <returns>The formatted message.<para>格式化后的消息。</para></returns>
    internal static string DescribeLastError(string prefix)
        => WinUsbDriverNativeMethods.DescribeLastWin32Error(prefix);

    /// <summary>
    /// Decodes a hexadecimal SHA-1 digest as the uppercase reference tag a catalog member requires.
    /// <para>把 SHA-1 十六进制摘要解码为编录条目要求的全大写引用标签。</para>
    /// </summary>
    /// <param name="hash">The digest bytes.<para>摘要字节。</para></param>
    /// <returns>The uppercase hexadecimal tag.<para>全大写十六进制标签。</para></returns>
    internal static string ToReferenceTag(ReadOnlySpan<byte> hash)
    {
        var builder = new StringBuilder(hash.Length * 2);
        foreach (var value in hash)
        {
            builder.Append(value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}