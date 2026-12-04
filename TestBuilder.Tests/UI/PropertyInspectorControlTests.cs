using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using FluentAssertions;
using TestBuilder.Blocks.Api;
using TestBuilder.Blocks.Elma365;
using TestBuilder.Blocks.Wait;
using TestBuilder.Core.Scenarios;
using TestBuilder.UI.Controls;
using TestBuilder.UI.Json;
using Xunit;

namespace TestBuilder.Tests.UI;

/// <summary>
/// Smoke-тесты инспектора свойств.
/// </summary>
public sealed class PropertyInspectorControlTests
{
    [Fact]
    public void Bind_WaitBlock_CreatesEditorControls()
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            control.Bind(new WaitBlock());

            control.Controls.Count.Should().BeGreaterThan(0);
            control.Controls[0].Controls.Count.Should().BeGreaterThan(0);
        });
    }

    [Fact]
    public void Bind_ApiRequestBlock_EditsMethodAuthAndRandomButtons()
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            var block = new ApiRequestBlock();
            control.Bind(block);

            var table = control.Controls.OfType<TableLayoutPanel>().Single();

            var method = GetEditor<ComboBox>(table, "Метод");
            var methodItems = method.Items.Cast<object>().Select(item => item.ToString()).ToArray();
            methodItems.Should().Contain("GET");
            methodItems.Should().Contain("POST");
            methodItems.Should().Contain("PUT");
            methodItems.Should().Contain("DELETE");
            method.SelectedItem = method.Items.Cast<object>().Single(item => item.ToString() == "PUT");
            block.Method.Should().Be(HttpMethodType.Put);

            var auth = GetEditor<ComboBox>(table, "Авторизация");
            auth.SelectedItem = auth.Items.Cast<object>().Single(item => item.ToString() == "Bearer");
            block.AuthType.Should().Be(HttpAuthType.Bearer);

            var token = GetEditor<TextBox>(table, "Bearer-токен");
            token.Text = "secret-token";
            block.AuthToken.Should().Be("secret-token");

            var bodyEditor = GetEditor<Control>(table, "Тело");
            var buttons = Descendants(bodyEditor).OfType<Button>().Select(button => button.Text).ToArray();
            buttons.Should().Contain("UUID");
            buttons.Should().Contain("Число");
        });
    }

    [Fact]
    public void Bind_CheckDataBlock_ShowsAppCodeAndSearchModes()
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            control.Bind(new CheckDataBlock());

            var table = control.Controls.OfType<TableLayoutPanel>().Single();
            var labels = table.Controls.OfType<Label>().Select(label => label.Text).ToArray();
            labels.Should().Contain("Код приложения");
            labels.Should().Contain("Поиск");
            labels.Should().Contain("Фильтр");
            labels.Should().Contain("Токен Elma365");
            labels.Should().NotContain("Тип объекта");

            var search = GetEditor<ComboBox>(table, "Поиск");
            var modes = search.Items.Cast<object>().Select(item => item.ToString()).ToArray();
            modes.Should().Contain("По ID");
            modes.Should().Contain("По фильтру");
        });
    }

    [Fact]
    public void Bind_CheckDataFilter_ShowsJsonPathSuggestions()
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            var variables = new[]
            {
                new JsonVariableInfo(
                    "requestJson",
                    new[] { "requestJson", "requestJson.customer", "requestJson.customer.name" }),
            };

            control.Bind(new CheckDataBlock(), variables);
            var table = control.Controls.OfType<TableLayoutPanel>().Single();
            var filterPanel = GetEditor<Control>(table, "Фильтр");
            var filterBox = Descendants(filterPanel).OfType<TextBox>().Single();
            var suggestions = Descendants(filterPanel).OfType<ListBox>().Single();

            filterBox.Text = string.Empty;
            filterBox.SelectionStart = 0;
            filterBox.AppendText("{$requestJson.");

            suggestions.Items.Cast<object>()
                .Select(item => item.ToString())
                .Should()
                .Contain("requestJson.customer.name");
        });
    }

    [Fact]
    public void Bind_CheckDataFilter_SuggestsAllJsonFieldTypes()
    {
        RunOnSta(() =>
        {
            var scenario = new TestScenario
            {
                Blocks =
                {
                    new ApiRequestBlock
                    {
                        BodyType = HttpBodyType.Json,
                        Body = """{"field1":"{{random.uuid}}","field2":true,"field3":"qwerty"}""",
                        SaveRequestJson = true,
                        SaveRequestJsonVariable = "requestJson",
                    },
                    new CheckDataBlock(),
                },
            };
            var variables = JsonVariableCatalog.Build(scenario, beforeBlockIndex: 1);

            using var control = new PropertyInspectorControl();
            control.Bind(new CheckDataBlock(), variables);
            var table = control.Controls.OfType<TableLayoutPanel>().Single();
            var filterPanel = GetEditor<Control>(table, "Фильтр");
            var filterBox = Descendants(filterPanel).OfType<TextBox>().Single();
            var suggestions = Descendants(filterPanel).OfType<ListBox>().Single();

            filterBox.Text = string.Empty;
            filterBox.SelectionStart = 0;
            filterBox.AppendText("{$requestJson.");

            var items = suggestions.Items.Cast<object>()
                .Select(item => item.ToString())
                .ToArray();
            items.Should().Contain("requestJson.field1");
            items.Should().Contain("requestJson.field2");
            items.Should().Contain("requestJson.field3");
        });
    }

    [Theory]
    [InlineData("60")]
    [InlineData("60с")]
    [InlineData("00:01:00")]
    public void Bind_WaitBlock_DurationAcceptsSecondsAndPersists(string input)
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            var block = new WaitBlock();
            control.Bind(block);

            var table = control.Controls.OfType<TableLayoutPanel>().Single();
            var duration = GetEditor<TextBox>(table, "Длительность");
            duration.Text = input;
            RaiseLeave(duration);

            block.Duration.Should().Be(TimeSpan.FromMinutes(1));
            duration.Text.Should().Be("00:01:00");
        });
    }

    [Fact]
    public void Bind_CheckDataFieldChecks_CanDeleteRow()
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            var block = new CheckDataBlock
            {
                FieldChecks =
                {
                    new TestBuilder.Core.Checks.JsonPathCheck { Path = "$.status" },
                },
            };
            control.Bind(block);

            var table = control.Controls.OfType<TableLayoutPanel>().Single();
            var grid = GetEditor<DataGridView>(table, "Проверки полей");

            ClickDeleteButton(grid);

            block.FieldChecks.Should().BeEmpty();
        });
    }

    [Fact]
    public void Bind_ApiResponseChecks_CanDeleteRow()
    {
        RunOnSta(() =>
        {
            using var control = new PropertyInspectorControl();
            var block = new ApiRequestBlock
            {
                ResponseChecks =
                {
                    new TestBuilder.Core.Checks.JsonPathCheck { Path = "$.id" },
                },
            };
            control.Bind(block);

            var table = control.Controls.OfType<TableLayoutPanel>().Single();
            var grid = GetEditor<DataGridView>(table, "Проверки ответа");

            ClickDeleteButton(grid);

            block.ResponseChecks.Should().BeEmpty();
        });
    }

    private static void ClickDeleteButton(DataGridView grid)
    {
        if (grid.BindingContext is null)
        {
            grid.BindingContext = new BindingContext();
        }

        grid.CreateControl();
        grid.Rows.Count.Should().BeGreaterThan(0);

        var button = grid.Columns.OfType<DataGridViewButtonColumn>().Single();
        var onClick = typeof(DataGridView).GetMethod(
            "OnCellContentClick",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        onClick.Should().NotBeNull();
        onClick!.Invoke(
            grid,
            new object[] { new DataGridViewCellEventArgs(button.Index, 0) });
    }

    private static T GetEditor<T>(TableLayoutPanel table, string labelText)
        where T : Control
    {
        var label = table.Controls
            .OfType<Label>()
            .Single(item => item.Text == labelText);
        var row = table.GetRow(label);
        return table.GetControlFromPosition(1, row) as T
               ?? throw new InvalidOperationException($"Редактор для '{labelText}' не найден.");
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static void RaiseLeave(Control control)
    {
        typeof(Control)
            .GetMethod("OnLeave", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(control, new object[] { EventArgs.Empty });
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
