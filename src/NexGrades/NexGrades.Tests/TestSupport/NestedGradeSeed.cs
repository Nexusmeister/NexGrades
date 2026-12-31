namespace NexGrades.Tests.TestSupport;

/// <summary>
/// A grade sheet with a tree of three levels: "Oral" (30) with "Poem" (40) and "Lessons" (60), the latter with "Tasks"
/// and "Talk" (50 each), and "Written" (70). The seeded bucket of <see cref="GradeSheetSeed"/> is "Written".
/// </summary>
internal sealed record NestedGradeSeed(GradeSheetSeed Sheet, int Oral, int Poem, int Lessons, int Tasks, int Talk, int Written)
{
    public static async Task<NestedGradeSeed> CreateAsync(SqliteTestDatabase db, decimal talkWeight = 50m)
    {
        var sheet = await GradeSheetSeed.CreateAsync(db, bucketWeight: 70m);
        var oral = await sheet.AddBucketAsync("Oral", 30m, sortOrder: 0);
        var poem = await sheet.AddBucketAsync("Poem", 40m, sortOrder: 0, oral);
        var lessons = await sheet.AddBucketAsync("Lessons", 60m, sortOrder: 0, oral);
        var tasks = await sheet.AddBucketAsync("Tasks", 50m, sortOrder: 0, lessons);
        var talk = await sheet.AddBucketAsync("Talk", talkWeight, sortOrder: 0, lessons);
        return new NestedGradeSeed(sheet, oral, poem, lessons, tasks, talk, sheet.BucketId);
    }
}
