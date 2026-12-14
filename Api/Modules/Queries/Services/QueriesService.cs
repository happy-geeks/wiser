using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Api.Core.Helpers;
using Api.Core.Services;
using Api.Modules.Branches.Interfaces;
using Api.Modules.Queries.Interfaces;
using Api.Modules.Queries.Models;
using Api.Modules.Tenants.Interfaces;
using GeeksCoreLibrary.Core.DependencyInjection.Interfaces;
using GeeksCoreLibrary.Core.Enums;
using GeeksCoreLibrary.Core.Extensions;
using GeeksCoreLibrary.Core.Helpers;
using GeeksCoreLibrary.Core.Interfaces;
using GeeksCoreLibrary.Core.Models;
using GeeksCoreLibrary.Modules.Databases.Interfaces;
using GeeksCoreLibrary.Modules.Exports.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Api.Modules.Queries.Services;

/// <summary>
/// Service for getting queries for the Wiser modules.
/// </summary>
public class QueriesService : IQueriesService, IScopedService
{
    private readonly IWiserTenantsService wiserTenantsService;
    private readonly IDatabaseConnection clientDatabaseConnection;
    private readonly IWiserItemsService wiserItemsService;
    private readonly IServiceProvider serviceProvider;
    private readonly IBranchesService branchesService;
    private readonly IDatabaseHelpersService databaseHelpersService;
    private readonly IExcelService excelService;
    private readonly ICsvService csvService;

    /// <summary>
    /// Creates a new instance of <see cref="QueriesService"/>.
    /// </summary>
    public QueriesService(IWiserTenantsService wiserTenantsService, IDatabaseConnection clientDatabaseConnection, IWiserItemsService wiserItemsService, IServiceProvider serviceProvider, IBranchesService branchesService, IDatabaseHelpersService databaseHelpersService, IExcelService excelService, ICsvService csvService)
    {
        this.wiserTenantsService = wiserTenantsService;
        this.clientDatabaseConnection = clientDatabaseConnection;
        this.wiserItemsService = wiserItemsService;
        this.serviceProvider = serviceProvider;
        this.branchesService = branchesService;
        this.databaseHelpersService = databaseHelpersService;
        this.excelService = excelService;
        this.csvService = csvService;
    }

    /// <inheritdoc />
    public async Task<ServiceResult<List<QueryModel>>> GetForExportModuleAsync(ClaimsIdentity identity)
    {
        var results = await GetQueriesForModuleAsync(identity, "show_in_export_module").ToListAsync();

        return new ServiceResult<List<QueryModel>>(results);
    }

    /// <inheritdoc />
    public async Task<ServiceResult<List<QueryModel>>> GetForCommunicationModuleAsync(ClaimsIdentity identity)
    {
        var results = await GetQueriesForModuleAsync(identity, "show_in_communication_module").ToListAsync();

        return new ServiceResult<List<QueryModel>>(results);
    }

    /// <inheritdoc />
    public async Task<ServiceResult<List<QueryModel>>> GetAsync(ClaimsIdentity identity)
    {
        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();

        var dataTable = await clientDatabaseConnection.GetAsync($"""
                                                                 SELECT
                                                                     query.id,
                                                                     query.description,
                                                                     query.query,
                                                                     query.show_in_export_module,
                                                                     query.show_in_communication_module,
                                                                     IFNULL(GROUP_CONCAT(permission.role_id), '') AS roles_with_permissions
                                                                 FROM {WiserTableNames.WiserQuery} AS query
                                                                 LEFT JOIN {WiserTableNames.WiserPermission} AS permission ON permission.query_id = query.id
                                                                 GROUP BY query.id
                                                                 """);

        var results = new List<QueryModel>();
        if (dataTable.Rows.Count == 0)
        {
            return new ServiceResult<List<QueryModel>>(results);
        }

        foreach (DataRow dataRow in dataTable.Rows)
        {
            results.Add(new QueryModel
            {
                Id = dataRow.Field<int>("id"),
                EncryptedId = await wiserTenantsService.EncryptValue(dataRow.Field<int>("id").ToString(), identity),
                Description = dataRow.Field<string>("description"),
                Query = dataRow.Field<string>("query"),
                ShowInExportModule = Convert.ToBoolean(dataRow["show_in_export_module"]),
                ShowInCommunicationModule = Convert.ToBoolean(dataRow["show_in_communication_module"]),
                RolesWithPermissions = dataRow.Field<string>("roles_with_permissions")
            });
        }

        return new ServiceResult<List<QueryModel>>(results);
    }

    /// <inheritdoc />
    public async Task<ServiceResult<QueryModel>> GetAsync(ClaimsIdentity identity, int id)
    {
        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();
        clientDatabaseConnection.ClearParameters();
        clientDatabaseConnection.AddParameter("id", id);
        var query = $"""
                     SELECT
                         query.id,
                         query.description,
                         query.query,
                         query.show_in_export_module,
                         query.show_in_communication_module,
                         IFNULL(GROUP_CONCAT(permission.role_id), '') AS roles_with_permissions
                     FROM {WiserTableNames.WiserQuery} AS query
                     LEFT JOIN {WiserTableNames.WiserPermission} AS permission ON permission.query_id = query.id
                     WHERE query.id = ?id
                     """;
        var dataTable = await clientDatabaseConnection.GetAsync(query);
        if (dataTable.Rows.Count == 0)
        {
            return new ServiceResult<QueryModel>
            {
                StatusCode = HttpStatusCode.NotFound,
                ErrorMessage = $"Wiser query with ID '{id}' does not exist."
            };
        }

        var dataRow = dataTable.Rows[0];
        var result = new QueryModel
        {
            Id = dataRow.Field<int>("id"),
            EncryptedId = await wiserTenantsService.EncryptValue(dataRow.Field<int>("id").ToString(), identity),
            Description = dataRow.Field<string>("description"),
            Query = dataRow.Field<string>("query"),
            ShowInExportModule = Convert.ToBoolean(dataRow["show_in_export_module"]),
            ShowInCommunicationModule = Convert.ToBoolean(dataRow["show_in_communication_module"]),
            RolesWithPermissions = dataRow.Field<string>("roles_with_permissions")
        };

        return new ServiceResult<QueryModel>(result);
    }

    /// <inheritdoc />
    public async Task<ServiceResult<QueryModel>> CreateAsync(ClaimsIdentity identity, string description)
    {
        if (String.IsNullOrEmpty(description))
        {
            return new ServiceResult<QueryModel>
            {
                StatusCode = HttpStatusCode.BadRequest,
                ErrorMessage = "'Description' must contain a value."
            };
        }

        var queryModel = new QueryModel
        {
            Description = description,
            Query = "",
            ShowInExportModule = false,
            ShowInCommunicationModule = false,
            RolesWithPermissions = ""
        };

        await databaseHelpersService.CheckAndUpdateTablesAsync([WiserTableNames.WiserIdMappings]);

        var tenant = await wiserTenantsService.GetSingleAsync(identity);
        var entityTypeSettings = await wiserItemsService.GetEntityTypeSettingsAsync("Query");
        var tablePrefix = wiserItemsService.GetTablePrefixForEntity(entityTypeSettings);

        var isOnBranch = !branchesService.IsMainBranch(tenant.ModelObject).ModelObject;

        var mainTenant = await wiserTenantsService.GetSingleAsync(tenant.ModelObject.TenantId, true);

        if (isOnBranch)
        {
            // When we are on a branch always create the id on both branch and main database.
            using var scope = serviceProvider.CreateScope();
            var mainDatabaseConnection = scope.ServiceProvider.GetRequiredService<IDatabaseConnection>();
            var mainBranchConnectionString = wiserTenantsService.GenerateConnectionStringFromTenant(mainTenant.ModelObject);
            await mainDatabaseConnection.ChangeConnectionStringsAsync(mainBranchConnectionString);

            queryModel.Id = (int)await branchesService.GenerateNewIdAsync($"{tablePrefix}{WiserTableNames.WiserQuery}",mainDatabaseConnection,clientDatabaseConnection);

            try
            {
                await LockTables(mainDatabaseConnection);
                await LockTables(clientDatabaseConnection);
                await CreateAsyncOnDataBase(mainDatabaseConnection, queryModel, identity, description);
                await CreateAsyncOnDataBase(clientDatabaseConnection, queryModel, identity, description);
            }
            finally
            {
                await UnlockTables(mainDatabaseConnection);
                await UnlockTables(clientDatabaseConnection);
            }
        }
        else
        {
            queryModel.Id = (int)await branchesService.GenerateNewIdAsync($"{tablePrefix}{WiserTableNames.WiserQuery}",clientDatabaseConnection);
            await CreateAsyncOnDataBase(clientDatabaseConnection, queryModel, identity, description);
        }

        return new ServiceResult<QueryModel>(queryModel);
    }

    private static async Task LockTables(IDatabaseConnection targetDatabase)
    {
        var lockQuery = $"""
                         LOCK TABLES
                         {WiserTableNames.WiserQuery} WRITE,
                         {WiserTableNames.WiserQuery} item READ,
                         {WiserTableNames.WiserUserRoles} user_role READ,
                         {WiserTableNames.WiserPermission} permission READ,
                         {WiserTableNames.WiserIdMappings} WRITE
                         """;

        await targetDatabase.ExecuteAsync(lockQuery);
    }

    private static async Task UnlockTables(IDatabaseConnection targetDatabase)
    {
        var unlockQuery = "UNLOCK TABLES";
        await targetDatabase.ExecuteAsync(unlockQuery);
    }

    private async Task CreateAsyncOnDataBase(IDatabaseConnection targetDatabase, QueryModel queryModel, ClaimsIdentity identity, string description)
    {
        using var scope = serviceProvider.CreateScope();

        try
        {
            var lockQuery = $"""
                             LOCK TABLES
                             {WiserTableNames.WiserQuery} WRITE,
                             {WiserTableNames.WiserQuery} item READ,
                             {WiserTableNames.WiserUserRoles} user_role READ,
                             {WiserTableNames.WiserPermission} permission READ,
                             {WiserTableNames.WiserIdMappings} WRITE
                             """;

            await targetDatabase.ExecuteAsync(lockQuery);

            var itemInsertQuery = $"""
                                   INSERT INTO {WiserTableNames.WiserQuery}
                                                   (
                                                       id,
                                                       description,
                                                       query,
                                                       show_in_export_module,
                                                       show_in_communication_module
                                                   )
                                                   VALUES
                                                   (
                                                       ?id,
                                                       ?description,
                                                       ?query,
                                                       ?show_in_export_module,
                                                       ?show_in_communication_module
                                                   );
                                   """;

            await targetDatabase.EnsureOpenConnectionForReadingAsync();
            targetDatabase.ClearParameters();
            targetDatabase.AddParameter("id", queryModel.Id);
            targetDatabase.AddParameter("description", queryModel.Description);
            targetDatabase.AddParameter("query", queryModel.Query);
            targetDatabase.AddParameter("show_in_export_module", queryModel.ShowInExportModule);
            targetDatabase.AddParameter("show_in_communication_module", queryModel.ShowInCommunicationModule);
            await targetDatabase.ExecuteAsync(itemInsertQuery);

            targetDatabase.AddParameter("tableName", $"{WiserTableNames.WiserQuery}");
            targetDatabase.AddParameter("id", queryModel.Id);

            var insertQuery = $"INSERT INTO {WiserTableNames.WiserIdMappings} (table_name, our_id, production_id) VALUES (?tableName, ?id, ?id)";
            await targetDatabase.ExecuteAsync(insertQuery);
        }
        finally
        {
            await UnlockTables(targetDatabase);
        }
    }

    /// <inheritdoc />
    public async Task<ServiceResult<bool>> UpdateAsync(ClaimsIdentity identity, QueryModel queryModel)
    {
        if (queryModel?.Description == null)
        {
            return new ServiceResult<bool>
            {
                StatusCode = HttpStatusCode.BadRequest,
                ErrorMessage = "Either 'Query' or 'Description' must contain a value."
            };
        }

        // Check if query exists.
        var queryResult = await GetAsync(identity, queryModel.Id);
        if (queryResult.StatusCode != HttpStatusCode.OK)
        {
            return new ServiceResult<bool>
            {
                ErrorMessage = queryResult.ErrorMessage,
                StatusCode = queryResult.StatusCode
            };
        }

        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();
        clientDatabaseConnection.ClearParameters();
        clientDatabaseConnection.AddParameter("id", queryModel.Id);
        clientDatabaseConnection.AddParameter("description", queryModel.Description);
        clientDatabaseConnection.AddParameter("query", queryModel.Query);
        clientDatabaseConnection.AddParameter("show_in_export_module", queryModel.ShowInExportModule);
        clientDatabaseConnection.AddParameter("show_in_communication_module", queryModel.ShowInCommunicationModule);

        var query = $"""
                     UPDATE {WiserTableNames.WiserQuery}
                     SET description = ?description,
                         query = ?query,
                         show_in_export_module = ?show_in_export_module,
                         show_in_communication_module = ?show_in_communication_module
                     WHERE id = ?id
                     """;

        await clientDatabaseConnection.ExecuteAsync(query);

        // Add the permissions for the roles that have been marked. Will only add new ones to preserve limited permissions.
        query = $"""
                 INSERT IGNORE INTO {WiserTableNames.WiserPermission} (role_id, query_id, permissions)
                 VALUES(?roleId, ?id, 15)
                 """;

        var roleIds = (queryModel.RolesWithPermissions ?? String.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rolesWithPermissions = String.Join(',', roleIds);

        foreach (var role in roleIds)
        {
            clientDatabaseConnection.AddParameter("roleId", role);
            await clientDatabaseConnection.ExecuteAsync(query);
        }

        // Delete permissions for the roles that are missing in the allowed roles.
        // An empty rolesWithPermissions clears all query permissions (FIND_IN_SET with '' matches nothing).
        clientDatabaseConnection.AddParameter("roles_with_permissions", rolesWithPermissions);
        query = $"DELETE FROM {WiserTableNames.WiserPermission} WHERE query_id = ?id AND query_id != 0 AND NOT FIND_IN_SET(role_id, ?roles_with_permissions)";
        await clientDatabaseConnection.ExecuteAsync(query);

        return new ServiceResult<bool>
        {
            StatusCode = HttpStatusCode.NoContent
        };
    }

    /// <inheritdoc />
    public async Task<ServiceResult<bool>> DeleteAsync(ClaimsIdentity identity, int id)
    {
        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();

        // Check if query exists.
        var queryResult = await GetAsync(identity, id);
        if (queryResult.StatusCode != HttpStatusCode.OK)
        {
            return new ServiceResult<bool>
            {
                ErrorMessage = queryResult.ErrorMessage,
                StatusCode = queryResult.StatusCode
            };
        }

        clientDatabaseConnection.ClearParameters();
        clientDatabaseConnection.AddParameter("id", id);

        var query = $"""
                     DELETE FROM {WiserTableNames.WiserQuery} WHERE id = ?id;
                     DELETE FROM {WiserTableNames.WiserPermission} WHERE query_id = ?id AND query_id != 0
                     """;
        await clientDatabaseConnection.ExecuteAsync(query);

        return new ServiceResult<bool>
        {
            StatusCode = HttpStatusCode.NoContent
        };
    }

    /// <inheritdoc />
    public async Task<ServiceResult<JToken>> GetQueryResultAsJsonAsync(ClaimsIdentity identity, int id, bool asKeyValuePair, List<KeyValuePair<string, object>> parameters)
    {
        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();
        clientDatabaseConnection.ClearParameters();
        clientDatabaseConnection.AddParameter("id", id);
        var query = $"SELECT query FROM {WiserTableNames.WiserQuery} WHERE id = ?id";
        var dataTable = await clientDatabaseConnection.GetAsync(query);
        if (dataTable.Rows.Count == 0)
        {
            return new ServiceResult<JToken>
            {
                StatusCode = HttpStatusCode.NotFound,
                ErrorMessage = $"Wiser query with ID '{id}' does not exist."
            };
        }

        if ((await wiserItemsService.GetUserQueryPermissionsAsync(id, IdentityHelpers.GetWiserUserId(identity)) & AccessRights.Read) == AccessRights.Nothing)
        {
            return new ServiceResult<JToken>
            {
                StatusCode = HttpStatusCode.Unauthorized,
                ErrorMessage = $"Wiser user '{IdentityHelpers.GetUserName(identity)}' has no permission to execute this query."
            };
        }

        query = dataTable.Rows[0].Field<string>("query");

        clientDatabaseConnection.ClearParameters();
        if (parameters != null)
        {
            foreach (var parameter in parameters)
            {
                clientDatabaseConnection.AddParameter(DatabaseHelpers.CreateValidParameterName(parameter.Key), parameter.Value);
            }
        }

        dataTable = await clientDatabaseConnection.GetAsync(query);
        var result = dataTable.Rows.Count == 0 ? [] : dataTable.ToJsonArray(skipNullValues: true);

        if (!asKeyValuePair)
        {
            return new ServiceResult<JToken>(result);
        }

        if (!dataTable.Columns.Contains("key") || !dataTable.Columns.Contains("value"))
        {
            return new ServiceResult<JToken>
            {
                StatusCode = HttpStatusCode.BadRequest,
                ErrorMessage = "The query result does not contain the expected columns 'key' and 'value'."
            };
        }

        var combinedResult = new JObject();

        foreach (var item in result)
        {
            combinedResult.Add(item["key"].ToString(), item["value"]);
        }

        return new ServiceResult<JToken>(combinedResult);
    }

    /// <inheritdoc />
    public async Task<ServiceResult<bool>> ExportToCsvAsync(ClaimsIdentity identity, string encryptedQueryId, Func<Stream> getOutputStream, char separator = ',')
    {
        var (query, statusCode, error) = await GetQueryForExportAsync(identity, encryptedQueryId);
        if (statusCode != HttpStatusCode.OK)
        {
            return new ServiceResult<bool>
            {
                StatusCode = statusCode,
                ErrorMessage = error
            };
        }

        DbDataReader dataReader;
        try
        {
            await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();
            clientDatabaseConnection.ClearParameters();
            dataReader = await clientDatabaseConnection.GetReaderAsync(query);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Headers are not committed yet, so the controller can still return a proper error response.
            return new ServiceResult<bool>
            {
                StatusCode = HttpStatusCode.InternalServerError,
                ErrorMessage = $"An error occurred while exporting the query to CSV: {exception.Message}"
            };
        }

        // Once the output stream is obtained, response headers may be sent. Do not catch streaming
        // failures here — rethrow so the connection is aborted instead of returning a truncated file.
        await using (dataReader)
        {
            var outputStream = getOutputStream();
            await csvService.DbDataReaderToCsvStreamAsync(dataReader, outputStream, separator.ToString());
        }

        return new ServiceResult<bool>(true);
    }

    /// <inheritdoc />
    public async Task<ServiceResult<bool>> ExportToExcelAsync(ClaimsIdentity identity, string encryptedQueryId, Func<Stream> getOutputStream)
    {
        var (query, statusCode, error) = await GetQueryForExportAsync(identity, encryptedQueryId);
        if (statusCode != HttpStatusCode.OK)
        {
            return new ServiceResult<bool>
            {
                StatusCode = statusCode,
                ErrorMessage = error
            };
        }

        DbDataReader dataReader;
        try
        {
            await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();
            clientDatabaseConnection.ClearParameters();
            dataReader = await clientDatabaseConnection.GetReaderAsync(query);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Headers are not committed yet, so the controller can still return a proper error response.
            return new ServiceResult<bool>
            {
                StatusCode = HttpStatusCode.InternalServerError,
                ErrorMessage = $"An error occurred while exporting the query to Excel: {exception.Message}"
            };
        }

        // Once the output stream is obtained, response headers may be sent. Do not catch streaming
        // failures here — rethrow so the connection is aborted instead of returning a truncated file.
        await using (dataReader)
        {
            var outputStream = getOutputStream();
            await excelService.DbDataReaderToExcelAsync(dataReader, outputStream);
        }

        return new ServiceResult<bool>(true);
    }

    /// <summary>
    /// Gets the query string for export operations, handling decryption, permission and export module validation.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="encryptedQueryId">The encrypted query ID.</param>
    /// <returns>A tuple containing the query string, status code, and error message if any.</returns>
    private async Task<(string query, HttpStatusCode statusCode, string error)> GetQueryForExportAsync(ClaimsIdentity identity, string encryptedQueryId)
    {
        // Decrypt the query ID
        int queryId;
        try
        {
            queryId = await wiserTenantsService.DecryptValue<int>(encryptedQueryId, identity);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or InvalidCastException or OverflowException)
        {
            return ("", HttpStatusCode.BadRequest, "Invalid encrypted query ID.");
        }

        // Get the query from the database and check if it's enabled for export
        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();
        clientDatabaseConnection.ClearParameters();
        clientDatabaseConnection.AddParameter("id", queryId);
        const string queryText = $"SELECT query, show_in_export_module FROM {WiserTableNames.WiserQuery} WHERE id = ?id";
        var dataTable = await clientDatabaseConnection.GetAsync(queryText);

        if (dataTable.Rows.Count == 0)
        {
            return ("", HttpStatusCode.NotFound, $"Wiser query with ID '{queryId}' does not exist.");
        }

        if ((await wiserItemsService.GetUserQueryPermissionsAsync(queryId, IdentityHelpers.GetWiserUserId(identity)) & AccessRights.Read) == AccessRights.Nothing)
        {
            return ("", HttpStatusCode.Unauthorized, $"Wiser user '{IdentityHelpers.GetUserName(identity)}' has no permission to execute this query.");
        }

        // Check if the query is enabled for export module
        var showInExportModule = Convert.ToBoolean(dataTable.Rows[0]["show_in_export_module"]);
        if (!showInExportModule)
        {
            return ("", HttpStatusCode.Forbidden, "This query is not enabled for export operations.");
        }

        var query = dataTable.Rows[0].Field<string>("query");
        return (query, HttpStatusCode.OK, null);
    }

    /// <summary>
    /// Get queries for a specific module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="showInModuleColumnName">The column name to check whether a query should be shown in a module. Example: "show_in_export_module".</param>
    /// <returns>The queries for the requested module.</returns>
    private async IAsyncEnumerable<QueryModel> GetQueriesForModuleAsync(ClaimsIdentity identity, string showInModuleColumnName)
    {
        await clientDatabaseConnection.EnsureOpenConnectionForReadingAsync();

        var dataTable = await clientDatabaseConnection.GetAsync($"""
                                                                 SELECT
                                                                     id,
                                                                     description
                                                                 FROM {WiserTableNames.WiserQuery}
                                                                 WHERE `{showInModuleColumnName}` = 1
                                                                 ORDER BY description ASC
                                                                 """);

        if (dataTable.Rows.Count == 0)
        {
            yield break;
        }

        foreach (DataRow dataRow in dataTable.Rows)
        {
            yield return new QueryModel
            {
                Id = dataRow.Field<int>("id"),
                EncryptedId = await wiserTenantsService.EncryptValue(dataRow.Field<int>("id").ToString(), identity),
                Description = dataRow.Field<string>("description")
            };
        }
    }
}