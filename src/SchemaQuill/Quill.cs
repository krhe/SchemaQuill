namespace SchemaQuill;

/// <summary>Starts model analysis or a generation job after importing the SchemaQuill namespace.</summary>
public static class Quill
{
    /// <summary>Analyzes the annotated root and its reachable types using the specified mapping rules.</summary>
    public static Result<SchemaModel> Analyze<T>(SchemaOptions? options = null) => SchemaQuill.Analyze<T>(options);

    /// <summary>Starts a new job with the built-in XML and JSON providers.</summary>
    public static GenerationJob<T> For<T>(SchemaOptions? options = null) => SchemaQuill.For<T>(options);
}
