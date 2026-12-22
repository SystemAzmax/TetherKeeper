using KeepAlive.Core.Models;

namespace KeepAlive.Tests.Settings;

public sealed class NetworkNameListTests
{
    [Fact]
    public void Create_TrimsNames_AndDropsEmptyAndDuplicates()
    {
        var list = NetworkNameList.Create([" iPhone ", "", null, "   ", "Android", "iPhone"]);

        Assert.Equal(["iPhone", "Android"], list);
    }

    [Fact]
    public void Create_KeepsNamesDifferingOnlyInCase()
    {
        // SSID は大文字と小文字を区別するため、別の名前として持つ
        Assert.Equal(["iPhone", "IPHONE"], NetworkNameList.Of("iPhone", "IPHONE"));
    }

    [Fact]
    public void Create_ReturnsEmpty_WhenNothingIsLeft()
    {
        Assert.Same(NetworkNameList.Empty, NetworkNameList.Create(null));
        Assert.Same(NetworkNameList.Empty, NetworkNameList.Of(" ", ""));
    }

    [Fact]
    public void Add_AppendsNewName_AndIgnoresEmptyOrExisting()
    {
        var list = NetworkNameList.Of("iPhone");

        Assert.Equal(["iPhone", "Android"], list.Add(" Android "));
        Assert.Equal(list, list.Add("iPhone"));
        Assert.Equal(list, list.Add(" "));
        Assert.Equal(list, list.Add(null));
        Assert.Equal(["iPhone"], list);
    }

    [Fact]
    public void Remove_RemovesOnlyExactName()
    {
        var list = NetworkNameList.Of("iPhone", "Android");

        Assert.Equal(["Android"], list.Remove("iPhone"));
        Assert.Equal(list, list.Remove("IPHONE"));
        Assert.Equal(list, list.Remove(null));
    }

    [Fact]
    public void Contains_IsCaseSensitive()
    {
        var list = NetworkNameList.Of("iPhone");

        Assert.True(list.Contains("iPhone"));
        Assert.False(list.Contains("IPHONE"));
        Assert.False(list.Contains(null));
    }

    [Fact]
    public void Equality_ComparesContentInOrder()
    {
        Assert.True(NetworkNameList.Of("a", "b") == NetworkNameList.Of("a", "b"));
        Assert.True(NetworkNameList.Of("a", "b") != NetworkNameList.Of("b", "a"));
        Assert.Equal(NetworkNameList.Of("a", "b").GetHashCode(), NetworkNameList.Of("a", "b").GetHashCode());
        Assert.False(NetworkNameList.Empty.Equals(null));
    }

    [Fact]
    public void ToString_JoinsWithSeparator()
    {
        Assert.Equal("iPhone、Android", NetworkNameList.Of("iPhone", "Android").ToString());
    }
}
