namespace PerfumeFactory.Business.Services;

/// <summary>Who is making the current request. The business layer only needs the name; the web project decides where it comes from.</summary>
public interface ICurrentUser
{
    string? UserName { get; }
}
