using TestBuilder.Blocks.Api;
using TestBuilder.UI.Json;

namespace TestBuilder.UI.Controls;

/// <summary>
/// Диалог настройки вложенного API-запроса.
/// </summary>
public sealed class NestedBlockDialog : Form
{
    /// <summary>
    /// Создаёт диалог для блока.
    /// </summary>
    /// <param name="block">Настраиваемый API-блок.</param>
    /// <param name="jsonVariables">Доступные JSON-переменные.</param>
    public NestedBlockDialog(
        ApiRequestBlock block,
        IReadOnlyList<JsonVariableInfo> jsonVariables)
    {
        ArgumentNullException.ThrowIfNull(block);

        Text = "Настройка запроса условия";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(720, 520);
        Size = new Size(860, 720);
        ShowInTaskbar = false;

        var inspector = new PropertyInspectorControl
        {
            Dock = DockStyle.Fill,
        };
        inspector.Bind(block, jsonVariables);

        var doneButton = new Button
        {
            Text = "Готово",
            Dock = DockStyle.Right,
            Width = 100,
            DialogResult = DialogResult.OK,
            UseVisualStyleBackColor = true,
        };

        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(4),
        };
        footer.Controls.Add(doneButton);

        Controls.Add(inspector);
        Controls.Add(footer);
        AcceptButton = doneButton;
        CancelButton = doneButton;
    }
}
