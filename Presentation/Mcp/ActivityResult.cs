using Domain.Entities;

namespace Presentation.Mcp;

public sealed record ActivityResult(
    Guid Id,
    string Name,
    Guid? CategoryId,
    DateOnly Date,
    TimeOnly StartTime,
    TimeOnly EndTime,
    bool IsCompleted)
{
    public static ActivityResult From(Activity activity) =>
        new(
            activity.Id,
            activity.Name,
            activity.CategoryId,
            activity.Date,
            activity.StartTime,
            activity.EndTime,
            activity.IsCompleted);
}
