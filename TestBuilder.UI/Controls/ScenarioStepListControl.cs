using TestBuilder.Core.Blocks;

namespace TestBuilder.UI.Controls;

/// <summary>
/// Левая панель сценария: список шагов и кнопка «Добавить» под каждым шагом.
/// </summary>
public sealed class ScenarioStepListControl : UserControl
{
    private readonly FlowLayoutPanel _flow;
    private readonly List<StepCardInfo> _cards = new();
    private readonly Func<string, string>? _typeDisplay;
    private IReadOnlyList<ITestBlock> _blocks = Array.Empty<ITestBlock>();
    private Guid? _selectedId;
    private bool _running;

    /// <summary>
    /// Создаёт контрол списка шагов.
    /// </summary>
    /// <param name="typeDisplay">Функция отображения типа блока.</param>
    public ScenarioStepListControl(Func<string, string>? typeDisplay = null)
    {
        _typeDisplay = typeDisplay;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(6),
            BackColor = SystemColors.Control,
        };
        Controls.Add(_flow);
        Resize += (_, _) => UpdateWidths();
    }

    /// <summary>
    /// Возникает при выборе шага пользователем.
    /// </summary>
    public event EventHandler? SelectionChanged;

    /// <summary>
    /// Возникает при нажатии «Добавить». Аргумент — позиция вставки.
    /// </summary>
    public event Action<int>? AddRequested;

    /// <summary>
    /// Идентификатор выбранного шага.
    /// </summary>
    public Guid? SelectedId => _selectedId;

    /// <summary>
    /// Перестраивает список шагов.
    /// </summary>
    /// <param name="blocks">Шаги сценария.</param>
    /// <param name="selectedId">Выбранный шаг.</param>
    public void SetBlocks(IReadOnlyList<ITestBlock> blocks, Guid? selectedId)
    {
        _blocks = blocks.ToArray();
        _selectedId = selectedId;
        Rebuild();
    }

    /// <summary>
    /// Обновляет заголовок и тип шага после редактирования.
    /// </summary>
    /// <param name="block">Изменённый блок.</param>
    public void RefreshBlock(ITestBlock block)
    {
        var info = _cards.FirstOrDefault(card => card.BlockId == block.Id);
        if (info is null)
        {
            return;
        }

        info.Title = block.Title;
        info.TypeName = GetTypeDisplay(block);
        UpdateCard(info);
    }

    /// <summary>
    /// Обновляет статус шага.
    /// </summary>
    /// <param name="blockId">Идентификатор блока.</param>
    /// <param name="status">Текст статуса.</param>
    /// <param name="color">Цвет статуса.</param>
    public void SetStatus(Guid blockId, string status, Color color)
    {
        var info = _cards.FirstOrDefault(card => card.BlockId == blockId);
        if (info is null)
        {
            return;
        }

        info.Status = status;
        info.StatusColor = color;
        UpdateCard(info);
    }

    /// <summary>
    /// Блокирует или разрешает редактирование списка во время запуска.
    /// </summary>
    /// <param name="running">Признак выполнения.</param>
    public void SetRunning(bool running)
    {
        _running = running;
        _flow.Enabled = !running;
        UpdateWidths();
    }

    private void Rebuild()
    {
        _flow.SuspendLayout();
        try
        {
            var oldControls = _flow.Controls.Cast<Control>().ToArray();
            _flow.Controls.Clear();
            foreach (var oldControl in oldControls)
            {
                oldControl.Dispose();
            }

            _cards.Clear();

            if (_blocks.Count == 0)
            {
                AddAddButton(0);
            }
            else
            {
                for (var index = 0; index < _blocks.Count; index++)
                {
                    AddStepCard(_blocks[index], index);
                    AddAddButton(index + 1);
                }
            }
        }
        finally
        {
            _flow.ResumeLayout(performLayout: true);
        }

        UpdateWidths();
    }

    private void AddStepCard(ITestBlock block, int index)
    {
        var button = new Button
        {
            Height = 64,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleLeft,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0, 0, 0, 6),
            Padding = new Padding(8, 0, 8, 0),
            Tag = block.Id,
        };
        button.FlatAppearance.BorderColor = Color.Silver;
        button.Click += (_, _) =>
        {
            _selectedId = block.Id;
            RefreshAllCards();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        };

        var info = new StepCardInfo(
            block,
            button,
            index,
            block.Title,
            GetTypeDisplay(block),
            "Ожидает",
            Color.White);
        _cards.Add(info);
        UpdateCard(info);
        _flow.Controls.Add(button);
    }

    private void AddAddButton(int insertIndex)
    {
        var button = new Button
        {
            Text = "Добавить",
            Height = 32,
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = true,
            BackColor = Color.FromArgb(245, 245, 245),
            Margin = new Padding(0, 0, 0, 10),
        };
        button.Click += (_, _) => AddRequested?.Invoke(insertIndex);
        _flow.Controls.Add(button);
    }

    private string GetTypeDisplay(ITestBlock block)
    {
        return _typeDisplay?.Invoke(block.BlockType) ?? block.BlockType;
    }

    private void RefreshAllCards()
    {
        foreach (var info in _cards)
        {
            UpdateCard(info);
        }
    }

    private void UpdateCard(StepCardInfo info)
    {
        info.Button.Text =
            $"{info.Index + 1}. {info.Title}{Environment.NewLine}{info.TypeName} · {info.Status}";
        info.Button.BackColor = info.BlockId == _selectedId
            ? Color.FromArgb(204, 228, 255)
            : info.StatusColor;
    }

    private void UpdateWidths()
    {
        var width = Math.Max(100, ClientSize.Width - 34);
        foreach (Control control in _flow.Controls)
        {
            control.Width = width;
        }
    }

    private sealed class StepCardInfo
    {
        public StepCardInfo(
            ITestBlock block,
            Button button,
            int index,
            string title,
            string typeName,
            string status,
            Color statusColor)
        {
            BlockId = block.Id;
            Button = button;
            Index = index;
            Title = title;
            TypeName = typeName;
            Status = status;
            StatusColor = statusColor;
        }

        public Guid BlockId { get; }

        public Button Button { get; }

        public int Index { get; }

        public string Title { get; set; }

        public string TypeName { get; set; }

        public string Status { get; set; }

        public Color StatusColor { get; set; }
    }
}
