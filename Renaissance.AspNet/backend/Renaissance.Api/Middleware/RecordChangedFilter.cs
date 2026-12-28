using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;

namespace Renaissance.Api.Middleware;

/// <summary>Answers 409 with a plain message when two people changed the same record.</summary>
public class RecordChangedFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var message = context.Exception switch
        {
            RecordChangedException changed => changed.Message,
            // Both saved in the same moment: the database let only the first one through.
            DbUpdateConcurrencyException => RecordChangedException.UnknownPerson,
            _ => null
        };

        if (message is not null)
        {
            context.Result = new ConflictObjectResult(message);
            context.ExceptionHandled = true;
        }
    }
}
