using UcrNext.Core;

namespace UcrNext.Core.Tests;

/// <summary>Which program starts with Windows: UCR-Next.exe or UCR.exe.</summary>
public class StartProgramTests
{
    [Theory]
    [InlineData("ucr", "UCR.exe")]
    [InlineData("UCR.EXE", "UCR.exe")]
    [InlineData("ucr-next", "UCR-Next.exe")]
    [InlineData("UCR-Next.exe", "UCR-Next.exe")]
    [InlineData("notepad", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Parses_names(string? text, string? expected) => Assert.Equal(expected, StartProgram.Parse(text));

    [Theory]
    [InlineData(@"""C:\Program Files\UCR-Next\UCR-Next.exe"" --background --start", "UCR-Next.exe")]
    [InlineData(@"""C:\Program Files\UCR-Next\UCR.exe"" --background --start", "UCR.exe")]
    [InlineData(@"C:\Program Files\UCR-Next\UCR.exe", "UCR.exe")]
    [InlineData(@"C:\UCR\ucr.exe --background", "UCR.exe")]
    [InlineData(@"C:\UCR\other.exe", null)]
    [InlineData(null, null)]
    public void Finds_the_program_in_a_start_command(string? command, string? expected) =>
        Assert.Equal(expected, StartProgram.FromCommand(command));

    [Fact]
    public void Reads_the_command_of_a_task()
    {
        const string xml = "<Task>\r\n<Exec>\r\n<Command>C:\\Tom &amp; Co\\UCR.exe</Command>\r\n<Arguments>--start</Arguments></Exec></Task>";
        Assert.Equal(@"C:\Tom & Co\UCR.exe", StartProgram.TaskCommand(xml));
        Assert.Null(StartProgram.TaskCommand("<Task></Task>"));
    }
}
