using KwaWicks.Infrastructure.DynamoDB;

namespace KwaWicks.Api.Extensions;

// Branch users get their own DynamoDB table; everyone else uses the main table.
public sealed class TableNameProvider
{
    public string Name { get; }

    public TableNameProvider(IHttpContextAccessor http, string mainTable)
    {
        var hubId = http.HttpContext?.User.GetHubId();
        Name = string.IsNullOrWhiteSpace(hubId) ? mainTable : BranchRepository.DataTableName(mainTable, hubId);
    }
}
