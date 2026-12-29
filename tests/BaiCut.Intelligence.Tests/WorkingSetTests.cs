namespace BaiCut.Intelligence.Tests;

public class WorkingSetTests
{
    [Theory]
    [InlineData(115, 145, 512)]
    [InlineData(579, 500, 1280)]
    [InlineData(318, 1500, 2048)]
    [InlineData(6480, 1500, 8192)]
    [InlineData(8000, 1500, 9728)]
    public void SmallPromptsDoNotReserveTheFullModelWindow(int input, int output, int capacity)
    {
        uint planned = LocalLanguageModel.ContextTokens(input, output);
        Assert.Equal((uint)capacity, planned);
        Assert.True(planned >= input + output + 32);
    }

    [Fact]
    public void OversizedPromptsFailBeforeCreatingAnUnboundedCache()
    {
        Assert.Throws<InvalidDataException>(() => LocalLanguageModel.ContextTokens(16380, 1500));
    }
}
