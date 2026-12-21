using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TestBuilder.Core.Blocks;
using TestBuilder.Core.Commands;
using TestBuilder.Core.Execution;
using TestBuilder.Core.Reports;
using TestBuilder.Core.Scenarios;
using TestBuilder.Core.Serialization;
using TestBuilder.UI.Blocks;
using TestBuilder.UI.Commands;
using TestBuilder.UI.Controls;
using TestBuilder.UI.Json;
using TestBuilder.UI.Updates;
using Environment = System.Environment;

namespace TestBuilder.UI;

/// <summary>
/// Главное окно Test Builder.
/// </summary>
public sealed class MainForm : Form
{
    private readonly IBlockRegistry _registry;
    private readonly TestRunner _runner;
    private readonly ScenarioService _scenarioService;
    private readonly ExecutionContextFactory _contextFactory;
    private readonly IReadOnlyList<IReportExporter> _exporters;
    private readonly ILogger<MainForm> _logger;
    private readonly UndoRedoStack _undoStack = new();

    private readonly ToolStrip _toolStrip;
    private readonly ToolStripButton _newButton;
    private readonly ToolStripButton _openButton;
    private readonly ToolStripButton _saveButton;
    private readonly ToolStripButton _runButton;
    private readonly ToolStripButton _stopButton;
    private readonly ToolStripButton _variablesButton;
    private readonly ToolStripButton _exportButton;
    private readonly ToolStripButton _undoButton;
    private readonly ToolStripButton _redoButton;

    private readonly SplitContainer _outerSplit;
    private readonly ScenarioStepListControl _scenarioSteps;
    private readonly Button _moveUpButton;
    private readonly Button _moveDownButton;
    private readonly Button _deleteButton;
    private readonly Button _duplicateButton;
    private readonly PropertyInspectorControl _inspector;
    private readonly GroupBox _inspectorGroup;
    private readonly GroupBox _logGroup;
    private readonly DataGridView _logGrid;

    private TestScenario _scenario = new() { Name = "Новый сценарий" };
    private string? _currentPath;
    private bool _isDirty;
    private bool _isRunning;
    private bool _isRefreshingList;
    private CancellationTokenSource? _cts;
    private RunReport? _lastReport;
    private IReadOnlyDictionary<string, object> _lastVariables =
        new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    private VariablesForm? _variablesForm;
    private Guid? _pendingSelection;

    /// <summary>
    /// Создаёт главное окно.
    /// </summary>
    public MainForm(
        IBlockRegistry registry,
        TestRunner runner,
        ScenarioService scenarioService,
        ExecutionContextFactory contextFactory,
        IEnumerable<IReportExporter> exporters,
        ILogger<MainForm> logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _scenarioService = scenarioService ?? throw new ArgumentNullException(nameof(scenarioService));
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _exporters = (exporters ?? throw new ArgumentNullException(nameof(exporters))).ToArray();
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        Text = "Test Builder";
        Name = nameof(MainForm);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1100, 700);
        ClientSize = new Size(1300, 850);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;

        _toolStrip = new ToolStrip
        {
            Dock = DockStyle.Top,
            GripStyle = ToolStripGripStyle.Hidden,
            RenderMode = ToolStripRenderMode.Professional,
            Padding = new Padding(6, 2, 6, 2),
        };

        _newButton = CreateToolButton("Новый", "Новый сценарий (Ctrl+N)", OnNewClick);
        _openButton = CreateToolButton("Открыть", "Открыть сценарий (Ctrl+O)", OnOpenClick);
        _saveButton = CreateToolButton("Сохранить", "Сохранить сценарий (Ctrl+S)", OnSaveClick);
        _runButton = CreateToolButton("Запустить", "Запустить сценарий (F5)", OnRunClick);
        _stopButton = CreateToolButton("Стоп", "Остановить выполнение (Esc)", OnStopClick);
        _variablesButton = CreateToolButton(
            "Переменные",
            "Показать сохранённые переменные",
            OnVariablesClick);
        _exportButton = CreateToolButton("Экспорт отчёта", "Экспортировать последний отчёт", OnExportClick);
        _undoButton = CreateToolButton("Отменить", "Отменить последнее действие", OnUndoClick);
        _redoButton = CreateToolButton("Повторить", "Повторить отменённое действие", OnRedoClick);

        _toolStrip.Items.AddRange(new ToolStripItem[]
        {
            _newButton,
            _openButton,
            _saveButton,
            new ToolStripSeparator(),
            _runButton,
            _stopButton,
            _variablesButton,
            new ToolStripSeparator(),
            _exportButton,
            new ToolStripSeparator(),
            _undoButton,
            _redoButton,
        });

        _outerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
        };

        _scenarioSteps = new ScenarioStepListControl(GetBlockTypeDisplay)
        {
            Dock = DockStyle.Fill,
        };

        _moveUpButton = CreateScenarioButton("▲", "Переместить вверх");
        _moveDownButton = CreateScenarioButton("▼", "Переместить вниз");
        _deleteButton = CreateScenarioButton("🗑", "Удалить шаг");
        _duplicateButton = CreateScenarioButton("Дублировать", "Дублировать шаг");
        _duplicateButton.Width = 105;

        var scenarioButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(4, 4, 4, 4),
        };
        scenarioButtons.Controls.Add(_moveUpButton);
        scenarioButtons.Controls.Add(_moveDownButton);
        scenarioButtons.Controls.Add(_deleteButton);
        scenarioButtons.Controls.Add(_duplicateButton);

        var scenarioGroup = new GroupBox
        {
            Text = "Сценарий",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        scenarioGroup.Controls.Add(_scenarioSteps);
        scenarioGroup.Controls.Add(scenarioButtons);
        _outerSplit.Panel1.Controls.Add(scenarioGroup);

        _inspector = new PropertyInspectorControl { Dock = DockStyle.Fill };
        _inspectorGroup = new GroupBox
        {
            Text = "Настройка шага",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        _inspectorGroup.Controls.Add(_inspector);

        _logGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = SystemColors.Window,
            BorderStyle = BorderStyle.None,
            EditMode = DataGridViewEditMode.EditProgrammatically,
        };
        _logGrid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _logGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Время", FillWeight = 10 });
        _logGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Шаг", FillWeight = 24 });
        _logGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Статус", FillWeight = 12 });
        _logGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Длительность", FillWeight = 12 });
        _logGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Сообщение", FillWeight = 42 });
        _logGrid.Columns.Add(new DataGridViewButtonColumn
        {
            HeaderText = "Детали",
            FillWeight = 8,
            FlatStyle = FlatStyle.Flat,
            UseColumnTextForButtonValue = false,
        });
        _logGrid.CellContentClick += OnLogCellContentClick;

        _logGroup = new GroupBox
        {
            Text = "Ход выполнения",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
            Visible = false,
        };
        _logGroup.Controls.Add(_logGrid);

        var mainPanel = new Panel { Dock = DockStyle.Fill };
        mainPanel.Controls.Add(_inspectorGroup);
        mainPanel.Controls.Add(_logGroup);
        _outerSplit.Panel2.Controls.Add(mainPanel);

        Controls.Add(_outerSplit);
        Controls.Add(_toolStrip);
        _toolStrip.BringToFront();

        _scenarioSteps.SelectionChanged += OnScenarioSelectionChanged;
        _scenarioSteps.AddRequested += OnAddRequested;
        _inspector.ValueChanged += OnInspectorValueChanged;
        _moveUpButton.Click += (_, _) => MoveSelectedBlock(-1);
        _moveDownButton.Click += (_, _) => MoveSelectedBlock(1);
        _deleteButton.Click += (_, _) => DeleteSelectedBlock();
        _duplicateButton.Click += (_, _) => DuplicateSelectedBlock();
        _undoStack.Changed += (_, _) => UpdateCommandStates();
        FormClosing += OnFormClosingHandler;
        KeyDown += OnMainFormKeyDown;

        _logger.LogInformation("Главное окно Test Builder инициализировано.");

        RefreshBlockList();
        UpdateTitle();
        UpdateCommandStates();
    }

    /// <inheritdoc />
    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            if (UpdateService.IsDevelopmentBuild())
            {
                return;
            }

            var options = UpdateOptions.Load();
            if (!options.CheckOnStartup || !options.IsConfigured)
            {
                return;
            }

            var service = new UpdateService(logger: _logger);
            var update = await service.CheckForUpdatesAsync(options, CancellationToken.None);
            if (update is null)
            {
                return;
            }

            using var dialog = new UpdateDialog(update, service, options, _logger);
            dialog.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось проверить обновления Test Builder.");
        }
    }

    /// <inheritdoc />
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        _outerSplit.Panel1MinSize = 260;
        _outerSplit.Panel2MinSize = 500;

        _outerSplit.SplitterDistance = Math.Clamp(
            320,
            _outerSplit.Panel1MinSize,
            Math.Max(_outerSplit.Panel1MinSize, _outerSplit.Width - _outerSplit.Panel2MinSize));
    }

    private void OnAddRequested(int insertIndex)
    {
        if (_isRunning)
        {
            return;
        }

        var menu = new ContextMenuStrip();
        foreach (var factory in _registry.All())
        {
            var item = new ToolStripMenuItem(factory.DisplayName)
            {
                Tag = factory,
            };
            item.Click += (_, _) =>
            {
                if (item.Tag is IBlockFactory selectedFactory)
                {
                    AddBlockFromFactory(selectedFactory, insertIndex);
                }
            };
            menu.Items.Add(item);
        }

        if (menu.Items.Count > 0)
        {
            // ContextMenuStrip сначала завершает обработку клика по пункту
            // (OnItemClicked), и только потом можно безопасно освободить меню.
            // Синхронный Dispose в Closed приводит к ObjectDisposedException.
            menu.Closed += (_, _) =>
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try
                {
                    BeginInvoke(new Action(menu.Dispose));
                }
                catch (InvalidOperationException)
                {
                    // Форма уже закрывается — освобождение выполнит GC.
                }
            };
            menu.Show(Cursor.Position);
        }
    }

    private void AddBlockFromFactory(IBlockFactory factory, int insertIndex)
    {
        if (_isRunning)
        {
            return;
        }

        ITestBlock block;
        try
        {
            block = factory.Create();
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось создать блок «{factory.DisplayName}»: {ex.Message}");
            return;
        }

        if (string.IsNullOrWhiteSpace(block.Title))
        {
            block.Title = factory.DisplayName;
        }

        insertIndex = Math.Clamp(insertIndex, 0, _scenario.Blocks.Count);
        _pendingSelection = block.Id;

        _undoStack.Push(new AddBlockCommand(_scenario, block, insertIndex));
        MarkDirty();
        RefreshBlockList();
    }

    private void DuplicateSelectedBlock()
    {
        if (_isRunning || SelectedBlock is not { } selected)
        {
            return;
        }

        try
        {
            var options = JsonSetup.CreateDefault(_registry);
            var json = JsonSerializer.Serialize(selected, typeof(ITestBlock), options);
            var clone = JsonSerializer.Deserialize<ITestBlock>(json, options)
                        ?? throw new InvalidOperationException("Клон блока не создан.");

            clone.Id = Guid.NewGuid();
            clone.Title = "Копия — " + (string.IsNullOrWhiteSpace(selected.Title) ? "шаг" : selected.Title);

            var index = _scenario.Blocks.IndexOf(selected);
            _pendingSelection = clone.Id;
            _undoStack.Push(new AddBlockCommand(_scenario, clone, index + 1));
            MarkDirty();
            RefreshBlockList();
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось дублировать блок: {ex.Message}");
        }
    }

    private void MoveSelectedBlock(int direction)
    {
        if (_isRunning || SelectedBlock is not { } selected)
        {
            return;
        }

        var index = _scenario.Blocks.IndexOf(selected);
        var newIndex = index + direction;
        if (index < 0 || newIndex < 0 || newIndex >= _scenario.Blocks.Count)
        {
            return;
        }

        _pendingSelection = selected.Id;
        _undoStack.Push(new MoveBlockCommand(_scenario, index, newIndex));
        MarkDirty();
        RefreshBlockList();
    }

    private void DeleteSelectedBlock()
    {
        if (_isRunning || SelectedBlock is not { } selected)
        {
            return;
        }

        var index = _scenario.Blocks.IndexOf(selected);
        if (index < 0)
        {
            return;
        }

        _pendingSelection = index + 1 < _scenario.Blocks.Count
            ? _scenario.Blocks[index + 1].Id
            : index > 0
                ? _scenario.Blocks[index - 1].Id
                : null;

        _undoStack.Push(new RemoveBlockCommand(_scenario, selected, index));
        MarkDirty();
        RefreshBlockList();
    }

    private void OnUndoClick(object? sender, EventArgs e)
    {
        if (_isRunning || !_undoStack.CanUndo)
        {
            return;
        }

        _pendingSelection = null;
        _undoStack.Undo();
        MarkDirty();
        RefreshBlockList();
    }

    private void OnRedoClick(object? sender, EventArgs e)
    {
        if (_isRunning || !_undoStack.CanRedo)
        {
            return;
        }

        _pendingSelection = null;
        _undoStack.Redo();
        MarkDirty();
        RefreshBlockList();
    }

    private void RefreshBlockList()
    {
        var selectedId = _pendingSelection ?? SelectedBlock?.Id;
        _pendingSelection = null;

        if (selectedId is null && _scenario.Blocks.Count > 0)
        {
            selectedId = _scenario.Blocks[0].Id;
        }

        _isRefreshingList = true;
        try
        {
            _scenarioSteps.SetBlocks(_scenario.Blocks, selectedId);
        }
        finally
        {
            _isRefreshingList = false;
        }

        if (selectedId is not null)
        {
            var selected = _scenario.Blocks.FirstOrDefault(block => block.Id == selectedId.Value);
            _inspector.Bind(selected, selected is null ? null : BuildJsonVariables());
        }
        else
        {
            _inspector.Bind(null);
        }

        if (!_isRunning)
        {
            ShowInspector();
        }

        UpdateCommandStates();
    }

    private void OnScenarioSelectionChanged(object? sender, EventArgs e)
    {
        if (_isRefreshingList)
        {
            return;
        }

        _inspector.Bind(SelectedBlock, BuildJsonVariables());
        if (!_isRunning)
        {
            ShowInspector();
        }

        UpdateCommandStates();
    }

    private void ShowInspector()
    {
        _logGroup.Visible = false;
        _inspectorGroup.Visible = true;
        _inspectorGroup.BringToFront();
    }

    private void ShowRunLog()
    {
        _inspectorGroup.Visible = false;
        _logGroup.Visible = true;
        _logGroup.BringToFront();
    }

    private IReadOnlyList<JsonVariableInfo> BuildJsonVariables()
    {
        var index = GetSelectedIndex();
        return index > 0
            ? JsonVariableCatalog.Build(_scenario, index)
            : Array.Empty<JsonVariableInfo>();
    }

    private void OnInspectorValueChanged(object? sender, EventArgs e)
    {
        if (_isRunning)
        {
            return;
        }

        if (SelectedBlock is { } block)
        {
            _scenarioSteps.RefreshBlock(block);
        }

        MarkDirty();
    }

    private void OnNewClick(object? sender, EventArgs e)
    {
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        _scenario = new TestScenario { Name = "Новый сценарий" };
        _currentPath = null;
        _isDirty = false;
        _lastReport = null;
        _undoStack.Clear();
        _inspector.Bind(null);
        _logGrid.Rows.Clear();
        SetSavedVariables(null);
        RefreshBlockList();
        UpdateTitle();
        UpdateCommandStates();
    }

    private void OnOpenClick(object? sender, EventArgs e)
    {
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "Открыть сценарий",
            Filter = "Test Builder scenario (*.tbtest)|*.tbtest|JSON (*.json)|*.json|Все файлы (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var scenario = _scenarioService.Load(dialog.FileName);
            _scenario = scenario;
            _currentPath = dialog.FileName;
            _isDirty = false;
            _lastReport = null;
            _undoStack.Clear();
            _logGrid.Rows.Clear();
            SetSavedVariables(null);
            RefreshBlockList();
            UpdateTitle();
            UpdateCommandStates();
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось открыть сценарий:{Environment.NewLine}{ex.Message}");
        }
    }

    private void OnSaveClick(object? sender, EventArgs e)
    {
        SaveScenario();
    }

    private bool SaveScenario()
    {
        var path = _currentPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Сохранить сценарий",
                Filter = "Test Builder scenario (*.tbtest)|*.tbtest|Все файлы (*.*)|*.*",
                DefaultExt = "tbtest",
                AddExtension = true,
                FileName = string.IsNullOrWhiteSpace(_scenario.Name) ? "scenario.tbtest" : _scenario.Name + ".tbtest",
            };

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return false;
            }

            path = dialog.FileName;
        }

        try
        {
            if (string.Equals(_scenario.Name, "Новый сценарий", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(_scenario.Name))
            {
                _scenario.Name = Path.GetFileNameWithoutExtension(path);
            }

            _scenarioService.Save(_scenario, path);
            _currentPath = path;
            _isDirty = false;
            UpdateTitle();
            _logger.LogInformation("Сценарий сохранён в {Path}.", path);
            return true;
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось сохранить сценарий:{Environment.NewLine}{ex.Message}");
            return false;
        }
    }

    private async void OnRunClick(object? sender, EventArgs e)
    {
        if (_isRunning)
        {
            return;
        }

        try
        {
            _scenarioService.Validate(_scenario);
        }
        catch (ValidationException ex)
        {
            ShowError(ex.Message);
            return;
        }
        catch (Exception ex)
        {
            ShowError($"Сценарий не прошёл валидацию:{Environment.NewLine}{ex.Message}");
            return;
        }

        RefreshBlockList();
        _logGrid.Rows.Clear();
        _lastReport = null;
        _exportButton.Enabled = false;
        SetSavedVariables(null);

        _cts = new CancellationTokenSource();
        var cts = _cts;
        SetRunning(true);

        var progress = new Progress<StepProgress>(step =>
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            BeginInvoke(new Action(() => UpdateProgress(step)));
        });

        TestBuilder.Core.Execution.ExecutionContext? executionContext = null;
        try
        {
            executionContext = await _contextFactory.CreateAsync(
                _scenario,
                cts.Token,
                ReportExecutionMessage);
            _lastReport = await _runner.RunAsync(_scenario, executionContext, progress);
            _logger.LogInformation(
                "Сценарий '{Name}' завершён. Успех: {Passed}.",
                _scenario.Name,
                _lastReport.AllPassed);
        }
        catch (OperationCanceledException)
        {
            AppendLog("-", "Выполнение", "Отменено", "", "Запуск сценария отменён.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ошибка запуска сценария.");
            ShowError($"Ошибка выполнения сценария:{Environment.NewLine}{ex.Message}");
            AppendLog("-", "Ошибка", "Ошибка", "", ex.Message);
        }
        finally
        {
            if (executionContext is not null)
            {
                SetSavedVariables(executionContext.Variables);
            }

            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
                cts.Dispose();
            }
            else
            {
                cts.Dispose();
            }

            SetRunning(false);
            UpdateCommandStates();
        }
    }

    private void OnStopClick(object? sender, EventArgs e)
    {
        _cts?.Cancel();
        _stopButton.Enabled = false;
    }

    private void OnVariablesClick(object? sender, EventArgs e)
    {
        if (_variablesForm is { IsDisposed: false })
        {
            _variablesForm.Activate();
            return;
        }

        _variablesForm = new VariablesForm();
        _variablesForm.FormClosed += (_, _) => _variablesForm = null;
        _variablesForm.UpdateVariables(_lastVariables);
        _variablesForm.Show(this);
    }

    private void SetSavedVariables(IReadOnlyDictionary<string, object>? variables)
    {
        _lastVariables = variables is null
            ? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object>(variables, StringComparer.OrdinalIgnoreCase);

        _variablesForm?.UpdateVariables(_lastVariables);
    }

    private void OnExportClick(object? sender, EventArgs e)
    {
        if (_lastReport is null)
        {
            MessageBox.Show(
                this,
                "Сначала выполните сценарий, чтобы сформировать отчёт.",
                "Test Builder",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Экспорт отчёта JSON",
            Filter = "JSON (*.json)|*.json",
            FilterIndex = 1,
            DefaultExt = "json",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(_scenario.Name)
                ? "report.json"
                : _scenario.Name + "-report.json",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        const string format = "json";
        var exporter = _exporters.FirstOrDefault(item =>
            string.Equals(item.Format, format, StringComparison.OrdinalIgnoreCase));

        if (exporter is null)
        {
            ShowError($"Экспортёр формата '{format}' не зарегистрирован.");
            return;
        }

        try
        {
            using var stream = File.Create(dialog.FileName);
            exporter.Export(_lastReport, stream);
            MessageBox.Show(
                this,
                $"Отчёт сохранён:{Environment.NewLine}{dialog.FileName}",
                "Test Builder",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось сохранить отчёт:{Environment.NewLine}{ex.Message}");
        }
    }

    private void ReportExecutionMessage(string message)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => ReportExecutionMessage(message)));
            return;
        }

        AppendLog(
            DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            "Мок",
            "Ожидание",
            string.Empty,
            message,
            Color.FromArgb(0, 102, 204));
    }

    private void UpdateProgress(StepProgress progress)
    {
        if (IsDisposed)
        {
            return;
        }

        _scenarioSteps.SetStatus(
            progress.BlockId,
            GetStatusText(progress.Status),
            GetStatusColor(progress.Status));

        var duration = progress.Result is null
            ? string.Empty
            : FormatDuration(progress.Result.Duration);
        var message = progress.Result?.Message ??
                      (progress.Status == StepStatus.Running ? "Выполняется…" : string.Empty);

        AppendLog(
            DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            progress.Title,
            GetStatusText(progress.Status),
            duration,
            message,
            GetStatusColor(progress.Status),
            progress.Result?.Output);
    }

    private void AppendLog(
        string time,
        string step,
        string status,
        string duration,
        string message,
        Color? color = null,
        IReadOnlyDictionary<string, object>? output = null)
    {
        var details = output is null ? null : BuildLogDetails(output);
        var hasDetails = !string.IsNullOrWhiteSpace(details);
        var rowIndex = _logGrid.Rows.Add(
            time,
            step,
            status,
            duration,
            message,
            hasDetails ? "+" : string.Empty);

        var row = _logGrid.Rows[rowIndex];
        if (color is not null)
        {
            row.DefaultCellStyle.BackColor = color.Value;
        }

        if (hasDetails)
        {
            row.Tag = new LogRowDetails(
                message,
                message + Environment.NewLine + Environment.NewLine + details);
        }

        if (rowIndex >= 0)
        {
            _logGrid.FirstDisplayedScrollingRowIndex = rowIndex;
        }
    }

    private static string? BuildLogDetails(IReadOnlyDictionary<string, object> output)
    {
        var method = GetOutputText(output, "requestMethod");
        var url = GetOutputText(output, "requestUrl");
        var requestBody = GetOutputText(output, "requestBody");
        var requestHeaders = GetOutputText(output, "requestHeaders");
        var requestQuery = GetOutputText(output, "requestQuery");
        var responseBody = GetOutputText(output, "responseBody");
        var statusCode = GetOutputText(output, "statusCode");

        if (method.Length == 0 &&
            url.Length == 0 &&
            requestBody.Length == 0 &&
            requestHeaders.Length == 0 &&
            requestQuery.Length == 0 &&
            responseBody.Length == 0)
        {
            return null;
        }

        var builder = new StringBuilder();
        if (method.Length > 0 || url.Length > 0)
        {
            builder.AppendLine("Запрос:");
            builder.AppendLine($"{method} {url}".Trim());
        }

        if (requestHeaders.Length > 0)
        {
            builder.AppendLine("Заголовки запроса:");
            builder.AppendLine(requestHeaders);
        }

        if (requestQuery.Length > 0)
        {
            builder.AppendLine("Query-параметры:");
            builder.AppendLine(requestQuery);
        }

        if (requestBody.Length > 0)
        {
            builder.AppendLine();
            builder.AppendLine("Тело запроса:");
            builder.AppendLine(requestBody);
        }

        if (responseBody.Length > 0 || statusCode.Length > 0)
        {
            builder.AppendLine();
            builder.AppendLine(statusCode.Length > 0
                ? $"Ответ Elma365 (HTTP {statusCode}):"
                : "Ответ Elma365:");
            if (responseBody.Length > 0)
            {
                builder.AppendLine(responseBody);
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static string GetOutputText(
        IReadOnlyDictionary<string, object> output,
        string key)
    {
        return output.TryGetValue(key, out var value)
            ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            : string.Empty;
    }

    private void OnLogCellContentClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != _logGrid.Columns.Count - 1)
        {
            return;
        }

        var row = _logGrid.Rows[e.RowIndex];
        if (row.Tag is not LogRowDetails details)
        {
            return;
        }

        details.Expanded = !details.Expanded;
        row.Cells[4].Value = details.Expanded
            ? details.FullMessage
            : details.ShortMessage;
        row.Cells[5].Value = details.Expanded ? "−" : "+";
        _logGrid.AutoResizeRow(e.RowIndex, DataGridViewAutoSizeRowMode.AllCells);
    }

    private void SetRunning(bool running)
    {
        _isRunning = running;
        _runButton.Enabled = !running;
        _stopButton.Enabled = running;
        _newButton.Enabled = !running;
        _openButton.Enabled = !running;
        _saveButton.Enabled = !running;
        _scenarioSteps.SetRunning(running);
        _inspector.Enabled = !running;

        if (running)
        {
            ShowRunLog();
        }

        UpdateCommandStates();
    }

    private void UpdateCommandStates()
    {
        _undoButton.Enabled = !_isRunning && _undoStack.CanUndo;
        _redoButton.Enabled = !_isRunning && _undoStack.CanRedo;
        _exportButton.Enabled = !_isRunning && _lastReport is not null;

        var hasSelection = SelectedBlock is not null;
        var index = GetSelectedIndex();
        _moveUpButton.Enabled = !_isRunning && hasSelection && index > 0;
        _moveDownButton.Enabled = !_isRunning && hasSelection && index >= 0 && index < _scenario.Blocks.Count - 1;
        _deleteButton.Enabled = !_isRunning && hasSelection;
        _duplicateButton.Enabled = !_isRunning && hasSelection;
    }

    private void MarkDirty()
    {
        if (_isDirty)
        {
            return;
        }

        _isDirty = true;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        var name = string.IsNullOrWhiteSpace(_scenario.Name) ? "Без имени" : _scenario.Name;
        Text = $"Test Builder — {name}{(_isDirty ? " *" : string.Empty)}";
    }

    private bool ConfirmDiscardChanges()
    {
        if (!_isDirty)
        {
            return true;
        }

        var result = MessageBox.Show(
            this,
            "В сценарии есть несохранённые изменения. Сохранить их?",
            "Test Builder",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);

        return result switch
        {
            DialogResult.Yes => SaveScenario(),
            DialogResult.No => true,
            _ => false,
        };
    }

    private void OnFormClosingHandler(object? sender, FormClosingEventArgs e)
    {
        if (_isRunning)
        {
            var result = MessageBox.Show(
                this,
                "Сценарий ещё выполняется. Остановить выполнение и закрыть окно?",
                "Test Builder",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _cts?.Cancel();
        }

        if (!ConfirmDiscardChanges())
        {
            e.Cancel = true;
        }
    }

    private void OnMainFormKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.N)
        {
            OnNewClick(sender, EventArgs.Empty);
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.O)
        {
            OnOpenClick(sender, EventArgs.Empty);
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.S)
        {
            OnSaveClick(sender, EventArgs.Empty);
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.F5)
        {
            OnRunClick(sender, EventArgs.Empty);
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Escape && _isRunning)
        {
            OnStopClick(sender, EventArgs.Empty);
            e.SuppressKeyPress = true;
        }
    }

    private ITestBlock? SelectedBlock =>
        _scenarioSteps.SelectedId is Guid selectedId
            ? _scenario.Blocks.FirstOrDefault(block => block.Id == selectedId)
            : null;

    private int GetSelectedIndex()
    {
        var selected = SelectedBlock;
        return selected is null ? -1 : _scenario.Blocks.IndexOf(selected);
    }

    private string GetBlockTypeDisplay(string blockType)
    {
        return _registry.Find(blockType)?.DisplayName ?? blockType;
    }

    private static ToolStripButton CreateToolButton(
        string text,
        string toolTip,
        EventHandler clickHandler)
    {
        var button = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            ToolTipText = toolTip,
            AutoToolTip = false,
            Margin = new Padding(2, 1, 2, 1),
        };
        button.Click += clickHandler;
        return button;
    }

    private static Button CreateScenarioButton(string text, string toolTip)
    {
        var button = new Button
        {
            Text = text,
            Width = 36,
            Height = 28,
            UseVisualStyleBackColor = true,
            Margin = new Padding(2, 0, 2, 0),
        };
        new ToolTip().SetToolTip(button, toolTip);
        return button;
    }

    private static string GetStatusText(StepStatus status)
    {
        return status switch
        {
            StepStatus.Success => "Успех",
            StepStatus.Failed => "Ошибка",
            StepStatus.Cancelled => "Отменён",
            StepStatus.Skipped => "Пропущен",
            StepStatus.Running => "Выполняется",
            _ => "Ожидает",
        };
    }

    private static Color GetStatusColor(StepStatus status)
    {
        return status switch
        {
            StepStatus.Running => Color.LightBlue,
            StepStatus.Success => Color.LightGreen,
            StepStatus.Failed => Color.LightCoral,
            StepStatus.Cancelled => Color.LightYellow,
            _ => Color.White,
        };
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " с";
    }

    private void ShowError(string message)
    {
        MessageBox.Show(this, message, "Test Builder", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private sealed class LogRowDetails
    {
        public LogRowDetails(string shortMessage, string fullMessage)
        {
            ShortMessage = shortMessage;
            FullMessage = fullMessage;
        }

        public string ShortMessage { get; }

        public string FullMessage { get; }

        public bool Expanded { get; set; }
    }
}
