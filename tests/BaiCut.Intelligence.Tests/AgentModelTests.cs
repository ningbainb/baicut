namespace BaiCut.Intelligence.Tests;

public sealed class AgentModelTests
{
    [Fact]
    public void DshUsesOnlyModelReferencesAndAnEphemeralOverride()
    {
        var choices=AgentModels.DshRows("""
            - id: llm-pi-ai
              config:
                providers:
                  opencode-go:
                    apiKey: secret
                    models:
                      - id: deepseek-v4.1-flash
                        name: Fast
                      - id: evil' --patch
            - id: agent-default-model
              name: "@deepseek-ai/dsh-agent-default-model"
              config:
                provider: openai-codex
                model: gpt-6-luna
            - id: ui-model-preferences
              config:
                recentModels:
                  - provider: openai-codex
                    model: gpt-6-luna
            - id: unrelated
              config:
                provider: bad
                model: secret
            """);
        Assert.Equal(["opencode-go/deepseek-v4.1-flash","openai-codex/gpt-6-luna"], choices.Select(x=>x.Slug));
        string patch=AgentModels.DshPatch(choices[0].Slug);
        Assert.Contains("agent-default-model",patch);
        Assert.Contains("deepseek-v4.1-flash",patch);
        Assert.DoesNotContain("secret",patch);
        Assert.DoesNotContain("permission",patch);
        Assert.Throws<InvalidDataException>(()=>AgentModels.DshPatch("unsafe/user\n- id: foo"));
        Assert.Throws<InvalidDataException>(()=>AgentModels.DshPatch("missing-provider"));
    }

    [Fact]
    public void ModelCatalogsKeepRealIdsInsteadOfColumnHeaders()
    {
        var agy=AgentModels.Parse(Engine.Antigravity,"Slug   Name\n---    ---\nflash-v2\tFlash (High)\nflash-v2  duplicate\n\u001b[32mpro\u001b[0m    Pro\n");
        Assert.Equal(["flash-v2","pro"],agy.Select(x=>x.Slug));
        Assert.Equal("Flash (High)",agy[0].Name);
        Assert.Single(AgentModels.Parse(Engine.OpenCode,"provider/model:free\r\nhttps://invalid.test/xxx\nwrong\n"));
        Assert.Single(AgentModels.Parse(Engine.Codex,"notice\n{\"models\":[{\"slug\":\"unit-test\",\"visibility\":\"list\"}]}"));
        Assert.Contains("demo",CodexCatalog.Label(new(Engine.Dsh,"a/demo")));
    }
}
