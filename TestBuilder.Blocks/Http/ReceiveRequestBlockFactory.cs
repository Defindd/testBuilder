using TestBuilder.Core.Blocks;

namespace TestBuilder.Blocks.Http;

/// <summary>
/// Фабрика блока «Прием запроса».
/// </summary>
public sealed class ReceiveRequestBlockFactory : IBlockFactory
{
    /// <inheritdoc />
    public string BlockType => ReceiveRequestBlock.TypeName;

    /// <inheritdoc />
    public string DisplayName => "Прием запроса";

    /// <inheritdoc />
    public string? IconKey => "mock";

    /// <inheritdoc />
    public ITestBlock Create() => new ReceiveRequestBlock();
}
