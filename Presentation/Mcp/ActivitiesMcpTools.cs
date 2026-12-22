using System.ComponentModel;
using Application.Activities;
using Application.Activities.Createactivity;
using Application.Activities.DeleteActivity;
using Application.Activities.GetActivity;
using Application.Activities.UpdateActivity;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Presentation.Mcp;

[McpServerToolType]
public static class ActivitiesMcpTools
{
    [McpServerTool(
        Name = "create_activity",
        ReadOnly = false,
        Destructive = false,
        OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Creates an activity and returns the created activity.")]
    public static async Task<ActivityResult> CreateActivity(
        [Description("Activity name.")] string name,
        [Description("Activity date in YYYY-MM-DD format.")] DateOnly date,
        [Description("Activity start time in HH:mm format.")] TimeOnly startTime,
        [Description("Activity end time in HH:mm format.")] TimeOnly endTime,
        CreateActivityUseCase useCase,
        CancellationToken cancellationToken)
    {
        var activity = await useCase.ExecuteAsync(name, date, startTime, endTime, cancellationToken);
        return ActivityResult.From(activity);
    }

    [McpServerTool(
        Name = "get_activities",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Returns all activities.")]
    public static async Task<ActivityResult[]> GetActivities(
        GetActivitiesUseCase useCase,
        CancellationToken cancellationToken)
    {
        var activities = await useCase.ExecuteAsync(cancellationToken);
        return activities.Select(activity => ActivityResult.From(activity)).ToArray();
    }

    [McpServerTool(
        Name = "get_activities_by_month",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Returns activities for a calendar month, ordered by date, start time, and ID.")]
    public static async Task<ActivityResult[]> GetActivitiesByMonth(
        [Description("Calendar year, from 1 through 9999.")] int year,
        [Description("Calendar month, from 1 through 12.")] int month,
        GetActivitiesByMonthUseCase useCase,
        CancellationToken cancellationToken)
    {
        if (year is < 1 or > 9999)
            throw new McpException("Year must be between 1 and 9999.");

        if (month is < 1 or > 12)
            throw new McpException("Month must be between 1 and 12.");

        var activities = await useCase.ExecuteAsync(year, month, cancellationToken);
        return activities.Select(activity => ActivityResult.From(activity)).ToArray();
    }

    [McpServerTool(
        Name = "get_activity_by_id",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Returns an activity by its ID.")]
    public static async Task<ActivityResult> GetActivityById(
        [Description("ID of the activity to retrieve.")] Guid activityId,
        GetActivityByIdUseCase useCase,
        CancellationToken cancellationToken)
    {
        var activity = await useCase.ExecuteAsync(activityId, cancellationToken);
        return ActivityResult.From(activity);
    }

    [McpServerTool(
        Name = "update_activity",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Updates the supplied fields of an activity and returns the updated activity.")]
    public static async Task<ActivityResult> UpdateActivity(
        [Description("ID of the activity to update.")] Guid activityId,
        UpdateActivityUseCase useCase,
        [Description("New activity name, if changing.")] string? name = null,
        [Description("New activity date in YYYY-MM-DD format, if changing.")] DateOnly? date = null,
        [Description("New activity start time in HH:mm format, if changing.")] TimeOnly? startTime = null,
        [Description("New activity end time in HH:mm format, if changing.")] TimeOnly? endTime = null,
        [Description("New category ID, if changing.")] Guid? categoryId = null,
        [Description("New completion state, if changing.")] bool? isCompleted = null,
        CancellationToken cancellationToken = default)
    {
        var data = new ActivityDataToUpdate(name, date, startTime, endTime, categoryId, isCompleted);
        var activity = await useCase.ExecuteAsync(activityId, data, cancellationToken);

        return ActivityResult.From(activity);
    }

    [McpServerTool(
        Name = "delete_activity",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Deletes an activity by its ID.")]
    public static async Task<string> DeleteActivity(
        [Description("ID of the activity to delete.")] Guid activityId,
        DeleteActivityUseCase useCase,
        CancellationToken cancellationToken)
    {
        await useCase.ExecuteAsync(activityId, cancellationToken);
        return "Activity deleted.";
    }
}
