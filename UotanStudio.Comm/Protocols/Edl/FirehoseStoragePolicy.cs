namespace UotanStudio.Comm.Protocols.Edl;

/// <summary>
/// The storage medium an EDL session declares to the programmer, and the single medium it may still fall back to
/// when the programmer refuses that name.
/// <para>EDL 会话向 programmer 声明的存储介质，以及该名称被拒绝时仍允许回退的那一种介质。</para>
/// </summary>
/// <remarks>
/// A configure NAK that names another medium is the only signal an EDL target gives about the medium it really
/// owns, and a programmer that acknowledges every name only fails later at its first storage command. This policy
/// turns that signal into a bounded choice: the declared medium stays the primary request, and at most one named
/// alternate may replace it, so a page that pins UFS never ends up programming an eMMC target without saying so.
/// <para>configure 的 NAK 指明另一种介质，是 EDL 目标关于自身真实介质的唯一信号；而对任意名称都确认的
/// programmer 直到首条存储命令才失败。该策略把这个信号收敛为有界选择：声明介质始终是首选请求，至多一种
/// 指定备选可以替代它，因此锁定 UFS 的页面绝不会在未声明的隐情下刷写 eMMC 目标。</para>
/// </remarks>
public sealed record FirehoseStoragePolicy
{
    /// <summary>
    /// Creates a policy that declares one medium and never switches away from it.
    /// <para>创建声明一种介质且绝不切换离开它的策略。</para>
    /// </summary>
    /// <param name="storageType">The medium sent in every configure request.
    /// <para>每次 configure 请求都发送的介质。</para></param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="storageType"/> is
    /// <see cref="FirehoseStorageType.Unknown"/>, which names no storage.
    /// <para><paramref name="storageType"/> 为不指向任何存储的 <see cref="FirehoseStorageType.Unknown"/>。</para></exception>
    public FirehoseStoragePolicy(FirehoseStorageType storageType)
        : this(storageType, fallbackStorageType: null)
    {
    }

    /// <summary>
    /// Creates a policy that declares one medium and allows exactly one fallback when the programmer refuses it.
    /// <para>创建声明一种介质并在 programmer 拒绝该名称时允许唯一一次回退的策略。</para>
    /// </summary>
    /// <param name="storageType">The medium sent in every first attempt.
    /// <para>每次首次尝试都发送的介质。</para></param>
    /// <param name="fallbackStorageType">The only medium a rejection may switch to, or <see langword="null"/> to
    /// pin <paramref name="storageType"/>.
    /// <para>拒绝时唯一允许切换到的介质；为 <see langword="null"/> 时锁定 <paramref name="storageType"/>。</para></param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="storageType"/> is
    /// <see cref="FirehoseStorageType.Unknown"/>, or <paramref name="fallbackStorageType"/> is
    /// <see cref="FirehoseStorageType.Unknown"/> or equal to <paramref name="storageType"/>.
    /// <para><paramref name="storageType"/> 为 <see cref="FirehoseStorageType.Unknown"/>，或
    /// <paramref name="fallbackStorageType"/> 为 <see cref="FirehoseStorageType.Unknown"/>、与
    /// <paramref name="storageType"/> 相同。</para></exception>
    public FirehoseStoragePolicy(FirehoseStorageType storageType, FirehoseStorageType? fallbackStorageType)
    {
        if (storageType == FirehoseStorageType.Unknown)
        {
            throw new ArgumentOutOfRangeException(nameof(storageType), storageType,
                "A storage policy must name a concrete medium. 存储策略必须指明具体介质。");
        }

        if (fallbackStorageType == FirehoseStorageType.Unknown)
        {
            throw new ArgumentOutOfRangeException(nameof(fallbackStorageType), fallbackStorageType,
                "The fallback medium must be concrete or absent. 回退介质必须具体或不存在。");
        }

        if (fallbackStorageType == storageType)
        {
            throw new ArgumentOutOfRangeException(nameof(fallbackStorageType), fallbackStorageType,
                "The fallback medium must differ from the declared medium. 回退介质必须与声明介质不同。");
        }

        StorageType = storageType;
        FallbackStorageType = fallbackStorageType;
    }

    /// <summary>
    /// Gets the medium every first configure request declares.
    /// <para>获取每次首次 configure 请求所声明的介质。</para>
    /// </summary>
    /// <value>The concrete declared medium, never <see cref="FirehoseStorageType.Unknown"/>.
    /// <para>声明的具体介质，绝不为 <see cref="FirehoseStorageType.Unknown"/>。</para></value>
    public FirehoseStorageType StorageType { get; }

    /// <summary>
    /// Gets the only medium a rejected configure may switch to.
    /// <para>获取被拒绝的 configure 唯一允许切换到的介质。</para>
    /// </summary>
    /// <value>The single permitted fallback, or <see langword="null"/> when the declared medium is pinned.
    /// <para>唯一允许的回退介质；声明介质被锁定时为 <see langword="null"/>。</para></value>
    public FirehoseStorageType? FallbackStorageType { get; }

    /// <summary>
    /// Reports whether the declared medium may be replaced by <paramref name="candidate"/>.
    /// <para>报告声明介质是否允许被 <paramref name="candidate"/> 替代。</para>
    /// </summary>
    /// <param name="candidate">The medium the target asked for.<para>目标要求的介质。</para></param>
    /// <returns><see langword="true"/> only when <paramref name="candidate"/> is the declared fallback and is not
    /// the declared medium itself; a pinned policy always reports <see langword="false"/>.
    /// <para>仅当 <paramref name="candidate"/> 是指定的回退介质且不等于声明介质时为 <see langword="true"/>；
    /// 锁定策略始终报告 <see langword="false"/>。</para></returns>
    public bool AllowsTransitionTo(FirehoseStorageType candidate) =>
        candidate != StorageType && candidate == FallbackStorageType;

    /// <summary>
    /// Reports whether the configured media name already satisfies this policy, so a configured session can be
    /// reused instead of renegotiating the same memory name.
    /// <para>报告当前配置的介质名称是否已满足该策略，使已配置会话可以复用而不必重新协商同一 memory 名称。</para>
    /// </summary>
    /// <param name="current">The medium the session is configured with now.
    /// <para>会话当前配置的介质。</para></param>
    /// <returns><see langword="true"/> when <paramref name="current"/> equals the declared medium.
    /// <para><paramref name="current"/> 等于声明介质时为 <see langword="true"/>。</para></returns>
    public bool IsSatisfiedBy(FirehoseStorageType current) => current == StorageType;
}