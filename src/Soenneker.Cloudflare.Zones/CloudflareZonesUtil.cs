using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;
using Soenneker.Cloudflare.OpenApiClient;
using Soenneker.Cloudflare.OpenApiClient.Models;
using Soenneker.Cloudflare.OpenApiClient.Zones;
using Soenneker.Cloudflare.OpenApiClient.Zones.Item;
using Soenneker.Cloudflare.Utils.Client.Abstract;
using Soenneker.Cloudflare.Zones.Abstract;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;

namespace Soenneker.Cloudflare.Zones;

/// <inheritdoc cref="ICloudflareZonesUtil" />
public sealed class CloudflareZonesUtil : ICloudflareZonesUtil
{
    private static readonly Action<ILogger, string?, Exception?> _logAdd =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Adding site {DomainName} to Cloudflare");

    private static readonly Action<ILogger, string?, string?, Exception?> _logAddSucceeded =
        LoggerMessage.Define<string?, string?>(LogLevel.Information, default, "Successfully added site {DomainName} with zone ID {ZoneId}");

    private static readonly Action<ILogger, string?, string?, Exception?> _logAddFailed =
        LoggerMessage.Define<string?, string?>(LogLevel.Error, default, "Cloudflare API error adding site {DomainName}. Request details: AccountId={AccountId}");

    private static readonly Action<ILogger, string?, Exception?> _logAddException =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error adding site {DomainName} to Cloudflare");

    private static readonly Action<ILogger, string?, Exception?> _logExists =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Checking if site {DomainName} exists in Cloudflare");

    private static readonly Action<ILogger, string?, string?, Exception?> _logExistsResult =
        LoggerMessage.Define<string?, string?>(LogLevel.Information, default, "Site {DomainName} {Exists} in Cloudflare");

    private static readonly Action<ILogger, string?, Exception?> _logExistsFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Cloudflare API error checking site existence for {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logExistsException =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error checking if site {DomainName} exists in Cloudflare");

    private static readonly Action<ILogger, string?, Exception?> _logGetIdCore =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Getting zone ID for domain {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logGetIdCoreWarning =
        LoggerMessage.Define<string?>(LogLevel.Warning, default, "No matching zone found for domain {DomainName}");

    private static readonly Action<ILogger, string?, string?, Exception?> _logGetIdCoreSucceeded =
        LoggerMessage.Define<string?, string?>(LogLevel.Information, default, "Successfully retrieved zone ID {ZoneId} for domain {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logRemove =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Removing site {DomainName} from Cloudflare");

    private static readonly Action<ILogger, string?, Exception?> _logRemoveWarning =
        LoggerMessage.Define<string?>(LogLevel.Warning, default, "Site {DomainName} not found in Cloudflare");

    private static readonly Action<ILogger, string?, Exception?> _logRemoveSucceeded =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Successfully removed site {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logRemoveFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Cloudflare API error removing site {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logRemoveException =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error removing site {DomainName} from Cloudflare");

    private static readonly Action<ILogger, string?, Exception?> _logGetCore =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Getting zone details for domain {DomainName}");

    private static readonly Action<ILogger, string?, string?, Exception?> _logGetCoreSucceeded =
        LoggerMessage.Define<string?, string?>(LogLevel.Information, default, "Successfully retrieved zone details for domain {DomainName} with ID {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logGetCoreFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Cloudflare API error getting zone details for {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logGetCoreException =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error getting zone details for domain {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logGetNameservers =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "Getting nameservers for domain {DomainName}");

    private static readonly Action<ILogger, int, string?, string?, Exception?> _logGetNameserversSucceeded =
        LoggerMessage.Define<int, string?, string?>(LogLevel.Information, default, "Successfully retrieved {Count} nameservers for domain {DomainName}: {Nameservers}");

    private static readonly Action<ILogger, string?, Exception?> _logGetNameserversFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Cloudflare API error getting nameservers for {DomainName}");

    private static readonly Action<ILogger, string?, Exception?> _logGetNameserversException =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error getting nameservers for domain {DomainName}");

    private readonly ILogger<CloudflareZonesUtil> _logger;
    private readonly ICloudflareClientUtil _clientUtil;

    public CloudflareZonesUtil(ILogger<CloudflareZonesUtil> logger, ICloudflareClientUtil clientUtil)
    {
        _logger = logger;
        _clientUtil = clientUtil;
    }

    public async ValueTask<string> Add(string domainName, string accountId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name cannot be empty", nameof(domainName));

        if (string.IsNullOrWhiteSpace(accountId))
            throw new ArgumentException("Account ID cannot be empty", nameof(accountId));

        // Validate domain name format
        if (Uri.CheckHostName(domainName) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid domain name format", nameof(domainName));

        _logAdd(_logger, domainName, null);

        try
        {
            CloudflareOpenApiClient client = await _clientUtil.Get(cancellationToken).NoSync();

            var request = new ZonesPostRequest
            {
                Name = domainName,
                Account = new ZonesPostRequestAccount
                {
                    Id = accountId
                },
                Type = ZonesType.Full
            };

            ZonesPost200Response? response = await client.Zones.PostAsync(request, cancellationToken: cancellationToken).NoSync();
            if (response == null)
            {
                throw new CloudflareApiException("Failed to add site - no response received", domainName);
            }

            if (response.Success != true)
            {
                ZonesMessagesItem? error = response.Errors?.FirstOrDefault();
                string errorMessage = error?.Message ?? "Unknown error";
                string errorCode = error?.Code?.ToString() ?? "Unknown";
                throw new CloudflareApiException($"Failed to add site - API call was not successful. Error: {errorCode} - {errorMessage}", domainName);
            }

            if (response.Result?.Id == null)
            {
                throw new CloudflareApiException("Failed to add site - no zone ID in response", domainName);
            }

            _logAddSucceeded(_logger, domainName, response.Result.Id, null);
            return response.Result.Id;
        }
        catch (ZonesApiResponseCommonFailure failure)
        {
            _logAddFailed(_logger, domainName, accountId, failure);
            throw new CloudflareApiException($"Failed to add site {domainName}: {failure.Message}", domainName, failure);
        }
        catch (Exception ex) when (ex is not CloudflareApiException and not OperationCanceledException)
        {
            _logAddException(_logger, domainName, ex);
            throw new CloudflareApiException($"Error adding site {domainName} to Cloudflare", domainName, ex);
        }
    }

    public async ValueTask<bool> Exists(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name cannot be empty", nameof(domainName));

        // Validate domain name format
        if (Uri.CheckHostName(domainName) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid domain name format", nameof(domainName));

        _logExists(_logger, domainName, null);

        try
        {
            CloudflareOpenApiClient client = await _clientUtil.Get(cancellationToken).NoSync();

            var requestConfig = new Action<RequestConfiguration<ZonesRequestBuilder.ZonesRequestBuilderGetQueryParameters>>(config =>
            {
                config.QueryParameters.Name = domainName;
            });

            ZonesGet200Response? response = await client.Zones.GetAsync(requestConfig, cancellationToken: cancellationToken).NoSync();
            if (response == null)
            {
                throw new CloudflareApiException("Failed to check site existence - no response received", domainName);
            }

            if (response.Success != true)
            {
                ZonesMessagesItem? error = response.Errors?.FirstOrDefault();
                string errorMessage = error?.Message ?? "Unknown error";
                string errorCode = error?.Code?.ToString() ?? "Unknown";
                throw new CloudflareApiException($"Failed to check site existence - API call was not successful. Error: {errorCode} - {errorMessage}", domainName);
            }

            bool exists = response.Result is { Count: > 0 };
            
            _logExistsResult(_logger, domainName, exists ? "exists" : "does not exist", null);
            return exists;
        }
        catch (ZonesApiResponseCommonFailure failure)
        {
            _logExistsFailed(_logger, domainName, failure);
            throw new CloudflareApiException($"Failed to check site existence for {domainName}: {failure.Message}", domainName, failure);
        }
        catch (Exception ex) when (ex is not CloudflareApiException and not OperationCanceledException)
        {
            _logExistsException(_logger, domainName, ex);
            throw new CloudflareApiException($"Error checking if site {domainName} exists in Cloudflare", domainName, ex);
        }
    }

    public ValueTask<string?> GetId(string domainName, CancellationToken cancellationToken = default) =>
        GetIdCore(domainName, null, cancellationToken);

    public ValueTask<string?> GetId(string domainName, string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return GetIdCore(domainName, apiKey, cancellationToken);
    }

    private async ValueTask<string?> GetIdCore(string domainName, string? apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name cannot be empty", nameof(domainName));

        // Validate domain name format
        if (Uri.CheckHostName(domainName) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid domain name format", nameof(domainName));

        _logGetIdCore(_logger, domainName, null);

        try
        {
            ZonesZone? zone = apiKey == null
                ? await Get(domainName, cancellationToken).NoSync()
                : await Get(domainName, apiKey, cancellationToken).NoSync();

            if (zone?.Id == null)
            {
                _logGetIdCoreWarning(_logger, domainName, null);
                return null;
            }

            _logGetIdCoreSucceeded(_logger, zone.Id, domainName, null);
            return zone.Id;
        }
        catch (CloudflareZoneNotFoundException)
        {
            _logGetIdCoreWarning(_logger, domainName, null);
            return null;
        }
    }

    public async ValueTask<bool> Remove(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name cannot be empty", nameof(domainName));

        // Validate domain name format
        if (Uri.CheckHostName(domainName) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid domain name format", nameof(domainName));

        _logRemove(_logger, domainName, null);

        try
        {
            IRequestAdapter adapter = await _clientUtil.GetRequestAdapter(cancellationToken).NoSync();

            string? zoneId = await GetId(domainName, cancellationToken);
            if (zoneId == null)
            {
                _logRemoveWarning(_logger, domainName, null);
                return false;
            }

            ZonesApiResponseSingleId? response = await BuildZone(adapter, zoneId).DeleteAsync(cancellationToken: cancellationToken).NoSync();
            if (response == null)
            {
                throw new CloudflareApiException("Failed to remove site - no response received", domainName);
            }

            if (response.Success != true)
            {
                ZonesMessagesItem? error = response.Errors?.FirstOrDefault();
                string errorMessage = error?.Message ?? "Unknown error";
                string errorCode = error?.Code?.ToString() ?? "Unknown";
                throw new CloudflareApiException($"Failed to remove site - API call was not successful. Error: {errorCode} - {errorMessage}", domainName);
            }

            _logRemoveSucceeded(_logger, domainName, null);
            return true;
        }
        catch (ZonesApiResponseCommonFailure failure)
        {
            _logRemoveFailed(_logger, domainName, failure);
            throw new CloudflareApiException($"Failed to remove site {domainName}: {failure.Message}", domainName, failure);
        }
        catch (Exception ex) when (ex is not CloudflareApiException and not OperationCanceledException)
        {
            _logRemoveException(_logger, domainName, ex);
            throw new CloudflareApiException($"Error removing site {domainName} from Cloudflare", domainName, ex);
        }
    }

    public ValueTask<ZonesZone> Get(string domainName, CancellationToken cancellationToken = default) =>
        GetCore(domainName, null, cancellationToken);

    public ValueTask<ZonesZone> Get(string domainName, string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return GetCore(domainName, apiKey, cancellationToken);
    }

    private async ValueTask<ZonesZone> GetCore(string domainName, string? apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name cannot be empty", nameof(domainName));

        // Validate domain name format
        if (Uri.CheckHostName(domainName) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid domain name format", nameof(domainName));

        _logGetCore(_logger, domainName, null);

        try
        {
            CloudflareOpenApiClient client = apiKey == null
                ? await _clientUtil.Get(cancellationToken).NoSync()
                : await _clientUtil.Get(apiKey, cancellationToken).NoSync();

            var requestConfig = new Action<RequestConfiguration<ZonesRequestBuilder.ZonesRequestBuilderGetQueryParameters>>(config =>
            {
                config.QueryParameters.Name = domainName;
            });

            ZonesGet200Response? response = await client.Zones.GetAsync(requestConfig, cancellationToken: cancellationToken).NoSync();
            if (response == null)
            {
                throw new CloudflareApiException("Failed to get zone details - no response received", domainName);
            }

            if (response.Success != true)
            {
                ZonesMessagesItem? error = response.Errors?.FirstOrDefault();
                string errorMessage = error?.Message ?? "Unknown error";
                string errorCode = error?.Code?.ToString() ?? "Unknown";
                throw new CloudflareApiException($"Failed to get zone details - API call was not successful. Error: {errorCode} - {errorMessage}", domainName);
            }

            ZonesZone? zone = response.Result?.FirstOrDefault();

            if (zone?.Id == null)
            {
                throw new CloudflareZoneNotFoundException(domainName);
            }

            _logGetCoreSucceeded(_logger, domainName, zone.Id, null);
            return zone;
        }
        catch (ZonesApiResponseCommonFailure failure)
        {
            _logGetCoreFailed(_logger, domainName, failure);
            throw new CloudflareApiException($"Failed to get zone details for {domainName}: {failure.Message}", domainName, failure);
        }
        catch (Exception ex) when (ex is not CloudflareApiException and not OperationCanceledException)
        {
            _logGetCoreException(_logger, domainName, ex);
            throw new CloudflareApiException($"Error getting zone details for domain {domainName}", domainName, ex);
        }
    }

    public async ValueTask<List<string>> GetNameservers(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name cannot be empty", nameof(domainName));

        // Validate domain name format
        if (Uri.CheckHostName(domainName) != UriHostNameType.Dns)
            throw new ArgumentException("Invalid domain name format", nameof(domainName));

        _logGetNameservers(_logger, domainName, null);

        try
        {
            IRequestAdapter adapter = await _clientUtil.GetRequestAdapter(cancellationToken).NoSync();

            string? zoneId = await GetId(domainName, cancellationToken);
            if (string.IsNullOrEmpty(zoneId))
            {
                throw new CloudflareApiException($"Zone not found for domain {domainName}", domainName);
            }

            Zones0Get200Response? response = await BuildZone(adapter, zoneId).GetAsync(cancellationToken: cancellationToken).NoSync();

            if (response == null)
            {
                throw new CloudflareApiException("Failed to get zone details - no response received", domainName);
            }

            if (response.Success != true)
            {
                ZonesMessagesItem? error = response.Errors?.FirstOrDefault();
                string errorMessage = error?.Message ?? "Unknown error";
                string errorCode = error?.Code?.ToString() ?? "Unknown";
                throw new CloudflareApiException($"Failed to get zone details - API call was not successful. Error: {errorCode} - {errorMessage}", domainName);
            }

            if (response.Result?.NameServers is not { Count: > 0 })
            {
                throw new CloudflareApiException("Failed to get nameservers - no nameservers in response", domainName);
            }

            List<string> nameserverList = response.Result.NameServers;

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logGetNameserversSucceeded(_logger, nameserverList.Count, domainName, string.Join(", ", nameserverList), null);
            }

            return nameserverList;
        }
        catch (ZonesApiResponseCommonFailure failure)
        {
            _logGetNameserversFailed(_logger, domainName, failure);
            throw new CloudflareApiException($"Failed to get nameservers for {domainName}: {failure.Message}", domainName, failure);
        }
        catch (Exception ex) when (ex is not CloudflareApiException and not OperationCanceledException)
        {
            _logGetNameserversException(_logger, domainName, ex);
            throw new CloudflareApiException($"Error getting nameservers for domain {domainName}", domainName, ex);
        }
    }

    internal static WithZoneItemRequestBuilder BuildZone(IRequestAdapter adapter, string zoneId)
    {
        string baseUrl = adapter.BaseUrl ?? throw new InvalidOperationException("The Cloudflare request adapter has no base URL.");
        return new WithZoneItemRequestBuilder(new Dictionary<string, object> { ["baseurl"] = baseUrl, ["zoneId"] = zoneId }, adapter);
    }
}
