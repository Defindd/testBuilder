using System.Runtime.ExceptionServices;
using FluentAssertions;
using TestBuilder.Blocks.Wait;
using TestBuilder.UI.Controls;
using Xunit;

namespace TestBuilder.Tests.UI;

/// <summary>
/// Проверки левой панели сценария.
/// </summary>
public sealed class ScenarioStepListControlTests
{
    [Fact]
    public void SetBlocks_ShowsAddButtonUnderEveryStep()
    {
        RunOnSta(() =>
        {
            using var control = new ScenarioStepListControl();
            var blocks = new[] { new WaitBlock(), new WaitBlock() };

            control.SetBlocks(blocks, blocks[0].Id);

            var addButtons = Descendants(control)
                .OfType<Button>()
                .Where(button => button.Text == "Добавить")
                .ToArray();
            addButtons.Should().HaveCount(2);

            var requested = -1;
            control.AddRequested += index => requested = index;
            addButtons[1].PerformClick();
            requested.Should().Be(2);
        });
    }

    [Fact]
    public void ClickStep_RaisesSelectionChanged()
    {
        RunOnSta(() =>
        {
            using var control = new ScenarioStepListControl();
            var blocks = new[] { new WaitBlock(), new WaitBlock() };
            control.SetBlocks(blocks, blocks[0].Id);

            var stepButton = Descendants(control)
                .OfType<Button>()
                .Single(button => Equals(button.Tag, blocks[1].Id));

            control.SelectionChanged += (_, _) => { };
            stepButton.PerformClick();

            control.SelectedId.Should().Be(blocks[1].Id);
        });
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
