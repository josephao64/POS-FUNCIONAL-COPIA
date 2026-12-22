using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Models;

public sealed record ReceiptDayOption(string Value, string Label);

public sealed record ReceiptRuleVisualViewModel(
    string Method,
    ComprobanteRegla? Rule,
    HashSet<string> SelectedDays,
    IReadOnlyList<ReceiptDayOption> Days);
