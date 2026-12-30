namespace Suban;

/// <summary>可以缓存的资源怎样写 Cache-Control。</summary>
public static class CacheRules
{
    /// <summary>地址里带着内容哈希，内容变了地址就变。</summary>
    public const string Forever = "public, max-age=31536000, immutable";
    private const string Short = "public, max-age=300", Never = "private, no-store";

    /// <summary>
    /// 地址后面的 ?v= 和现在的内容对得上才能一直留着；没带或是旧的，只留五分钟。
    /// held 是因人而异的（没公开的书、管理员预览），谁也不许留。
    /// </summary>
    public static string Of(HttpRequest request, string hash, bool held) =>
        held ? Never : request.Query["v"] == hash ? Forever : Short;
}
