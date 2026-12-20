using Microsoft.Extensions.Logging;

namespace TestBuilder.UI.Updates;

/// <summary>
/// Диалог доступного обновления с прогрессом скачивания.
/// </summary>
public sealed class UpdateDialog : Form
{
    private readonly UpdateInfo _info;
    private readonly UpdateService _service;
    private readonly UpdateOptions _options;
    private readonly bool _autoInstall;
    private readonly ILogger _logger;
    private readonly Button _updateButton;
    private readonly Button _laterButton;
    private readonly ProgressBar _progressBar;
    private readonly Label _statusLabel;
    private CancellationTokenSource? _cts;

    /// <summary>
    /// Создаёт диалог обновления.
    /// </summary>
    public UpdateDialog(
        UpdateInfo info,
        UpdateService service,
        UpdateOptions options,
        ILogger? logger = null)
    {
        _info = info ?? throw new ArgumentNullException(nameof(info));
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _autoInstall = options.AutoInstall;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        Text = "Обновление Test Builder";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(620, 420);
        MinimumSize = new Size(620, 420);

        var header = new Label
        {
            Dock = DockStyle.Top,
            Height = 54,
            Padding = new Padding(12, 12, 12, 4),
            Font = new Font(Font, FontStyle.Bold),
            Text = $"Доступна версия {_info.Tag}",
        };

        var notes = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Text = string.IsNullOrWhiteSpace(_info.Notes)
                ? "Описание релиза доступно на GitHub."
                : _info.Notes,
            Margin = new Padding(12),
        };

        var notesPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 0, 12, 0),
        };
        notesPanel.Controls.Add(notes);

        _progressBar = new ProgressBar
        {
            Dock = DockStyle.Bottom,
            Height = 20,
            Margin = new Padding(12, 8, 12, 4),
        };

        _statusLabel = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            Padding = new Padding(12, 4, 12, 0),
            Text = _autoInstall
                ? "Обновление будет скачано и установлено автоматически."
                : "Нажмите «Обновить», чтобы скачать и установить новую версию.",
        };

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
        };
        _updateButton = new Button
        {
            Text = "Обновить",
            Width = 110,
            Height = 30,
            UseVisualStyleBackColor = true,
        };
        _updateButton.Click += async (_, _) => await StartUpdateAsync();
        _laterButton = new Button
        {
            Text = "Позже",
            Width = 90,
            Height = 30,
            UseVisualStyleBackColor = true,
        };
        _laterButton.Click += (_, _) => Close();
        buttons.Controls.Add(_updateButton);
        buttons.Controls.Add(_laterButton);

        Controls.Add(notesPanel);
        Controls.Add(header);
        Controls.Add(_progressBar);
        Controls.Add(_statusLabel);
        Controls.Add(buttons);

        Shown += (_, _) =>
        {
            if (_autoInstall)
            {
                BeginInvoke(new Action(async () => await StartUpdateAsync()));
            }
        };
        FormClosing += (_, _) => _cts?.Cancel();
    }

    private async Task StartUpdateAsync()
    {
        if (UpdateService.IsDevelopmentBuild())
        {
            _statusLabel.Text = "Автообновление недоступно в development-сборке.";
            return;
        }

        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _updateButton.Enabled = false;
        _laterButton.Enabled = false;
        _statusLabel.Text = "Скачивание обновления…";

        try
        {
            var progress = new Progress<int>(value => _progressBar.Value = Math.Clamp(value, 0, 100));
            await _service.DownloadAndInstallAsync(
                _info,
                _options,
                progress,
                _cts.Token);
            _statusLabel.Text = "Установка… Приложение будет перезапущено.";
            DialogResult = DialogResult.OK;
            Close();
            Application.Exit();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _statusLabel.Text = "Обновление отменено.";
                _updateButton.Enabled = true;
                _laterButton.Enabled = true;
            }

            _cts.Dispose();
            _cts = null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Не удалось установить обновление.");
            if (!IsDisposed)
            {
                _statusLabel.Text = "Ошибка обновления: " + ex.Message;
                _updateButton.Enabled = true;
                _laterButton.Enabled = true;
            }

            _cts.Dispose();
            _cts = null;
        }
    }
}
