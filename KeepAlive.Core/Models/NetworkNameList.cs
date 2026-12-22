using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeepAlive.Core.Models;

/// <summary>
/// ネットワークの名前の一覧 (変更できない)。前後の空白を除き、空の名前と重複 (大文字と小文字は区別する) を除いて、追加した順に持つ。
/// </summary>
/// <remarks>
/// <see cref="AppSettings"/> は record のため、一覧を持つと既定では参照で比べられ、同じ内容でも「変わった」と判定される。
/// それを避けるため、中身で比べる型にした。設定ファイルでは文字列の配列として読み書きする。
/// </remarks>
[JsonConverter(typeof(NetworkNameListJsonConverter))]
public sealed class NetworkNameList : IReadOnlyList<string>, IEquatable<NetworkNameList>
{
    private readonly string[] _names;

    private NetworkNameList(string[] names) => _names = names;

    /// <summary>空の一覧。</summary>
    public static NetworkNameList Empty { get; } = new([]);

    /// <summary>名前から一覧を作る。前後の空白を除き、空の名前と重複を除く。</summary>
    public static NetworkNameList Create(IEnumerable<string?>? names)
    {
        if (names is null)
            return Empty;

        var list = new List<string>();
        foreach (var name in names)
        {
            var trimmed = name?.Trim();
            if (!string.IsNullOrEmpty(trimmed) && !list.Contains(trimmed, StringComparer.Ordinal))
                list.Add(trimmed);
        }

        return list.Count == 0 ? Empty : new NetworkNameList([.. list]);
    }

    /// <summary>名前から一覧を作る。</summary>
    public static NetworkNameList Of(params string[] names) => Create(names);

    public int Count => _names.Length;

    public string this[int index] => _names[index];

    /// <summary>この名前が一覧にあるか (大文字と小文字を区別する。SSID は区別されるため)。</summary>
    public bool Contains(string? name) => name is not null && Array.IndexOf(_names, name) >= 0;

    /// <summary>名前を足した一覧を返す (空の名前や、すでにある名前なら同じ内容のまま)。</summary>
    public NetworkNameList Add(string? name) => Create([.. _names, name]);

    /// <summary>名前を除いた一覧を返す。</summary>
    public NetworkNameList Remove(string? name) => Create(_names.Where(n => n != name));

    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_names).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(NetworkNameList? other) =>
        other is not null && _names.AsSpan().SequenceEqual(other._names);

    public override bool Equals(object? obj) => Equals(obj as NetworkNameList);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var name in _names)
            hash.Add(name, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    public static bool operator ==(NetworkNameList? left, NetworkNameList? right) =>
        left is null ? right is null : left.Equals(right);

    public static bool operator !=(NetworkNameList? left, NetworkNameList? right) => !(left == right);

    /// <summary>画面やログに出す形 (例: iPhone、Android)。</summary>
    public override string ToString() => string.Join(CoreStrings.List_Separator, _names);
}

/// <summary><see cref="NetworkNameList"/> を文字列の配列として読み書きする。</summary>
public sealed class NetworkNameListJsonConverter : JsonConverter<NetworkNameList>
{
    /// <summary>手編集などで null になっていても、空の一覧として読む。</summary>
    public override bool HandleNull => true;

    public override NetworkNameList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return NetworkNameList.Empty;

        var names = JsonSerializer.Deserialize<string?[]>(ref reader, options);
        return NetworkNameList.Create(names);
    }

    public override void Write(Utf8JsonWriter writer, NetworkNameList value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var name in value)
            writer.WriteStringValue(name);
        writer.WriteEndArray();
    }
}
