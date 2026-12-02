namespace Bloodborne.Modding;

/// <summary>A package, a merge or a target refused under the standard; <see cref="Problems"/> lists every reason found.</summary>
public sealed class BbmodException : Exception
{
    public BbmodException()
        : this([])
    {
    }

    public BbmodException(string message)
        : this([message])
    {
    }

    public BbmodException(string message, Exception innerException)
        : base(message, innerException) => Problems = [message];

    public BbmodException(IReadOnlyList<string> problems)
        : base(problems is [var single] ? single : string.Join(Environment.NewLine, problems.Select(p => "- " + p))) =>
        Problems = problems;

    public IReadOnlyList<string> Problems { get; }
}
