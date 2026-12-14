using ExplorerHelper.Services;

namespace ExplorerHelper.Tests;

public class ExecutableInfoTests
{
    [Fact]
    public void Description_company_and_version_join_in_order()
    {
        Assert.Equal("Firefox Installer · Mozilla Corporation · 128.0",
            ExecutableInfo.Format("Firefox Installer", "Firefox", "Mozilla Corporation", "128.0"));
    }

    [Fact]
    public void Product_stands_in_for_a_missing_description()
    {
        Assert.Equal("7-Zip · Igor Pavlov",
            ExecutableInfo.Format("  ", "7-Zip", "Igor Pavlov", null));
    }

    [Fact]
    public void A_company_that_repeats_the_title_is_dropped()
    {
        Assert.Equal("Valve · 2.10", ExecutableInfo.Format("Valve", null, "valve", "2.10"));
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0, 0, 0, 0")]
    public void An_all_zero_version_says_nothing(string version)
    {
        Assert.Equal("Tool", ExecutableInfo.Format("Tool", null, null, version));
    }

    [Fact]
    public void Nothing_at_all_gives_null()
    {
        Assert.Null(ExecutableInfo.Format(null, "", " ", null));
    }

    [Theory]
    [InlineData(@"C:\x\setup.EXE", true)]
    [InlineData(@"C:\x\lib.dll", true)]
    [InlineData(@"C:\x\photo.jpg", false)]
    [InlineData(@"C:\x\noext", false)]
    public void Applies_only_to_files_that_carry_a_version_resource(string path, bool applies)
    {
        Assert.Equal(applies, ExecutableInfo.Applies(path));
    }

    [Fact]
    public void Reads_a_real_program()
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        if (!File.Exists(notepad))
            return;
        Assert.Contains("Microsoft", ExecutableInfo.Describe(notepad) ?? string.Empty);
    }

    [Fact]
    public void A_file_that_is_not_a_program_reads_as_null()
    {
        var path = Path.Combine(Path.GetTempPath(), $"eh-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "not a PE file");
        try
        {
            Assert.Null(ExecutableInfo.Describe(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
