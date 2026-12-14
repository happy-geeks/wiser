using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Threading.Tasks;
using Api.Core.Services;
using Api.Modules.Queries.Models;
using Newtonsoft.Json.Linq;

namespace Api.Modules.Queries.Interfaces;

/// <summary>
/// Service for getting queries for the Wiser modules.
/// </summary>
public interface IQueriesService
{
    /// <summary>
    /// Gets the queries that can be used for an export in the export module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <returns></returns>
    Task<ServiceResult<List<QueryModel>>> GetForExportModuleAsync(ClaimsIdentity identity);
        
    /// <summary>
    /// Gets the queries that can be used for setting up automatic communications via the communication module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <returns></returns>
    Task<ServiceResult<List<QueryModel>>> GetForCommunicationModuleAsync(ClaimsIdentity identity);
        
    /// <summary>
    /// Gets the queries that can be used in the admin module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <returns></returns>
    Task<ServiceResult<List<QueryModel>>> GetAsync(ClaimsIdentity identity);

    /// <summary>
    /// Gets the queries that can be used in the admin module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="id">The ID from wiser_query.</param>
    /// <returns></returns>
    Task<ServiceResult<QueryModel>> GetAsync(ClaimsIdentity identity, int id);

    /// <summary>
    /// Create query that can be used in the admin module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="description">The description of the new query.</param>
    /// <returns></returns>
    Task<ServiceResult<QueryModel>> CreateAsync(ClaimsIdentity identity, string description);

    /// <summary>
    /// Update query that can be used in the admin module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="queryModel">TThe query settings to save.</param>
    /// <returns></returns>
    Task<ServiceResult<bool>> UpdateAsync(ClaimsIdentity identity, QueryModel queryModel);

    /// <summary>
    /// Update query that can be used in the admin module.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="id">The ID from wiser_query.</param>
    /// <returns></returns>
    Task<ServiceResult<bool>> DeleteAsync(ClaimsIdentity identity, int id);

    /// <summary>
    /// Execute a query and return the results in JSON format.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="id">The ID from wiser_query.</param>
    /// <param name="asKeyValuePair">If set to true the result of the query will be converted to a single object. Only columns with the names "key" and "value" are used.</param>
    /// <param name="parameters">The parameters to set before executing the query.</param>
    /// <returns></returns>
    Task<ServiceResult<JToken>> GetQueryResultAsJsonAsync(ClaimsIdentity identity, int id, bool asKeyValuePair, List<KeyValuePair<string, object>> parameters);

    /// <summary>
    /// Export query results directly to a CSV stream for efficient streaming of large datasets.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="encryptedQueryId">The encrypted ID from wiser_query.</param>
    /// <param name="getOutputStream">Called only after validation succeeds; should set response headers and return the output stream.</param>
    /// <param name="separator">The character to use as field separator.</param>
    /// <returns></returns>
    Task<ServiceResult<bool>> ExportToCsvAsync(ClaimsIdentity identity, string encryptedQueryId, Func<Stream> getOutputStream, char separator = ',');

    /// <summary>
    /// Export query results to an Excel file with memory-efficient processing.
    /// </summary>
    /// <param name="identity">The identity of the authenticated user.</param>
    /// <param name="encryptedQueryId">The encrypted ID from wiser_query.</param>
    /// <param name="getOutputStream">Called only after validation succeeds; should set response headers and return the output stream.</param>
    /// <returns></returns>
    Task<ServiceResult<bool>> ExportToExcelAsync(ClaimsIdentity identity, string encryptedQueryId, Func<Stream> getOutputStream);
}