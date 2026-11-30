namespace PerfumeFactory.Business.Services;

/// <summary>A business rule was broken (bad input, not enough stock...). Becomes HTTP 400.</summary>
public class BusinessRuleException : Exception
{
    public BusinessRuleException(string message) : base(message) { }
}

/// <summary>Something asked for does not exist. Becomes HTTP 404.</summary>
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}
