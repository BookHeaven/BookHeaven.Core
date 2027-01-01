using BookHeaven.Core.Enums;

namespace BookHeaven.Core.Abstractions;

public interface IAlertService
{
    Task ShowAlertAsync(string title, string message, string? cancel = null);
    Task<bool> ShowConfirmationAsync(string title, string message, string? accept = null, string? cancel = null);
    Task<string> ShowPromptAsync(string title, string message, string? accept = null, string? cancel = null);
    Task ShowToastAsync(string message, AlertSeverity severity = AlertSeverity.Info);
}