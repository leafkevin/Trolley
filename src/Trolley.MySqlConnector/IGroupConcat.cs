namespace Trolley.MySqlConnector;

public interface IGroupConcat
{
    IGroupConcat OrderBy<TFields>(TFields fields);
    IGroupConcat OrderByDescending<TFields>(TFields fields);
    IGroupConcat Distinct();
    string ToValue();
}