namespace Tobira.Core.Tests;

public class AppInfoTests
{
    [Fact]
    public void ProductName_IsTobiraApp()
    {
        Assert.Equal("Tobira", AppInfo.ProductName);
    }

    [Fact]
    public void Description_IsNotEmpty()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.Description));
    }
}
