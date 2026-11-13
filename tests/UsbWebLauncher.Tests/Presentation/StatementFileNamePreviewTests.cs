using UsbWebLauncher.App.Browser;
using UsbWebLauncher.App.Configuration;
using UsbWebLauncher.App.Presentation;

namespace UsbWebLauncher.Tests.Presentation;

public sealed class StatementFileNamePreviewTests
{
    [Fact]
    public void UnknownIdentityDisablesCopy()
    {
        var model = new LauncherViewModel();
        Assert.Empty(model.StatementFileName);
        Assert.False(model.CanCopyStatementFileName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreviewUsesExportNamingAndRefreshesMonthAndAccount(bool postal)
    {
        var model = new LauncherViewModel();
        if (postal) model.SelectedBankFlow = BankFlowCatalog.PostalSavingsBank;
        model.SelectedExportNumber = 9;
        model.UpdateStatementPreview(" Synthetic/Company ", "0007");
        var identity = postal
            ? StatementExportIdentity.CreatePsbc(" Synthetic/Company ", "0007", 9)
            : StatementExportIdentity.Create(" Synthetic/Company ", "0007", 9);
        Assert.Equal(identity.FileStem + ".pdf", model.StatementFileName);
        Assert.True(model.CanCopyStatementFileName);
        Assert.Contains(model.StatementFileName, model.StatementFileNameText);

        model.SelectedExportNumber = 10;
        Assert.StartsWith("10-", model.StatementFileName);
        model.UpdateStatementPreview("Next Company", "0012");
        Assert.Contains("Next Company", model.StatementFileName);
        Assert.Contains("0012", model.StatementFileName);
        Assert.DoesNotContain("0007", model.StatementFileName);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Company", null)]
    [InlineData(null, "0007")]
    [InlineData("", "0007")]
    [InlineData("Company", "***7")]
    [InlineData("Company", "12345")]
    public void IncompleteIdentityClearsPreviousPreview(string? company, string? account)
    {
        var model = new LauncherViewModel();
        model.UpdateStatementPreview("Previous Company", "0007");
        model.UpdateStatementPreview(company, account);
        Assert.Empty(model.StatementFileName);
        Assert.False(model.CanCopyStatementFileName);
    }

    [Fact]
    public void SessionResetAndBankSwitchClearPreview()
    {
        var model = new LauncherViewModel();
        model.UpdateStatementPreview("Company", "0007");
        model.ResetSessionPresentation();
        Assert.Empty(model.StatementFileName);
        model.UpdateStatementPreview("Company", "0007");
        model.SelectedBankFlow = BankFlowCatalog.PostalSavingsBank;
        Assert.Empty(model.StatementFileName);
        model.UpdateStatementPreview("Company", "0007");
        model.BeginBankFlowSwitch();
        Assert.Empty(model.StatementFileName);
        Assert.False(model.CanCopyStatementFileName);
    }

    [Fact]
    public void IdentityAndMonthChangesNotifyBindings()
    {
        var model = new LauncherViewModel();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        model.UpdateStatementPreview("Company", "0007");
        Assert.Contains(nameof(model.StatementFileName), changed);
        Assert.Contains(nameof(model.StatementFileNameText), changed);
        Assert.Contains(nameof(model.CanCopyStatementFileName), changed);
        changed.Clear();
        model.SelectedExportNumber = 9;
        Assert.Contains(nameof(model.StatementFileName), changed);
    }
}
