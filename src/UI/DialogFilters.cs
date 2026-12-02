#if !KG_MOBILE && !KG_SWITCH
using System.Runtime.InteropServices;

namespace KuroakiGimmick.UI;

/// <summary>持有 SDL 异步工程选择器所需的原生 UTF-8 名称及扩展名，回调后统一释放。</summary>
internal sealed class DialogFilters : IDisposable
{
    readonly List<nint> strings = [];
    internal nint Address { get; private set; }
    internal int Count { get; }

    internal DialogFilters(bool project, bool save, bool legacy)
    {
        if (!project) return;
        (string Name, string Pattern)[] rows = save
            ? [(L.Get("SGV project"), legacy ? "json" : "sgv")]
            : [(L.Get("Projects and chart files"), "sgv;json;vsc;vsb;vsm;vsp"), (L.Get("All files"), "*")];
        Count = rows.Length;
        try
        {
            Address = Marshal.AllocCoTaskMem(2 * Count * nint.Size);
            foreach (var (name, pattern) in rows)
            {
                AddString(name);
                AddString(pattern);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void AddString(string value)
    {
        nint utf8 = Marshal.StringToCoTaskMemUTF8(value);
        strings.Add(utf8);
        Marshal.WriteIntPtr(Address, (strings.Count - 1) * nint.Size, utf8);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (nint utf8 in strings) Marshal.FreeCoTaskMem(utf8);
        strings.Clear();
        Marshal.FreeCoTaskMem(Address);
        Address = 0;
    }
}
#endif
