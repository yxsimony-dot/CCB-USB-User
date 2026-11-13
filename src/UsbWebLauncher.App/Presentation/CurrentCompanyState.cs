namespace UsbWebLauncher.App.Presentation;

// A read belongs to one connection/navigation epoch. Never retain a name across it.
public sealed class CurrentCompanyState
{
    private long epoch;
    private long? navigationEpoch;
    private bool devicePresent;
    private bool canRead;
    private bool navigationCanRetainDocument;
    public string Text { get; private set; } = "启动业务并登录后显示";
    public string? CompanyName { get; private set; }
    public string? AccountLast4 { get; private set; }

    public void SetDevicePresent(bool present)
    {
        if (present == devicePresent) return;
        devicePresent = present;
        epoch++;
        navigationEpoch = null;
        navigationCanRetainDocument = false;
        canRead = false;
        CompanyName = null;
        AccountLast4 = null;
        Text = present ? "登录后自动识别" : "USB Key 未连接";
    }

    public void NavigationStarting()
    {
        epoch++;
        navigationCanRetainDocument = canRead;
        navigationEpoch = devicePresent ? epoch : null;
        canRead = false;
        CompanyName = null;
        AccountLast4 = null;
        Text = devicePresent ? "登录后自动识别" : "USB Key 未连接";
    }

    public void NavigationCompleted(bool trustedAndSuccessful, bool documentRetained = false)
    {
        canRead = devicePresent && navigationEpoch == epoch &&
            (trustedAndSuccessful || documentRetained && navigationCanRetainDocument);
    }

    public long? BeginRead() => canRead ? epoch : null;

    public void Apply(long ticket, string? status, string? companyName, string? accountLast4 = null)
    {
        if (!canRead || ticket != epoch) return;
        var name = companyName?.Trim();
        CompanyName = status == "ready" && !string.IsNullOrWhiteSpace(name) && name.Length <= 232 &&
            !name.Any(char.IsControl) && !name.Contains('…') && !name.Contains("...")
            ? name : null;
        AccountLast4 = CompanyName is not null && accountLast4 is { Length: 4 } &&
            accountLast4.All(character => character is >= '0' and <= '9') ? accountLast4 : null;
        Text = CompanyName ?? (status == "ambiguous" ? "存在多个公司或账户，暂无法确认" : "登录后自动识别");
    }
}
