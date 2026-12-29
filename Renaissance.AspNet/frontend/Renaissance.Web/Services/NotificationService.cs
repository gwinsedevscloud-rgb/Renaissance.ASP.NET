namespace Renaissance.Web.Services;

public class NotificationService
{
    public string? Message { get; private set; }

    /// <summary>True when the message goes away by itself after a few seconds.</summary>
    public bool IsBrief { get; private set; }

    public void ShowSuccess(string message, bool brief = false) => (Message, IsBrief) = (message, brief);

    public string? TakeMessage()
    {
        var message = Message;
        Message = null;
        return message;
    }
}
