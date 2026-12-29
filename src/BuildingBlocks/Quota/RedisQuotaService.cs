using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace GhaylStack.Framework.Quota;

public sealed class RedisQuotaService : IQuotaService, IQuotaCounters
{
    private static readonly Action<ILogger, QuotaResource, Exception?> InvalidCounter =
        LoggerMessage.Define<QuotaResource>(
            LogLevel.Warning, new EventId(1501, nameof(InvalidCounter)),
            "The stored quota for {Resource} is not a signed 64-bit counter.");

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisQuotaService> _logger;
    private readonly string _prefix;
    private readonly int _retentionDays;
    private readonly QuotaMeter _meter;

    public RedisQuotaService(
        IConnectionMultiplexer redis,
        QuotaOptions options,
        QuotaPlanResolver planResolver,
        IEnumerable<IQuotaGaugeProvider> gauges,
        TimeProvider timeProvider,
        ILogger<RedisQuotaService> logger,
        IMultiTenantContextAccessor<AppTenantInfo>? tenantAccessor = null)
    {
        ArgumentNullException.ThrowIfNull(redis);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _redis = redis;
        _logger = logger;
        _prefix = RedisKeyPrefix.Normalize(options.KeyPrefix);
        _retentionDays = options.PeriodCounterRetentionDays;
        _meter = new QuotaMeter(this, options, planResolver, gauges, timeProvider, tenantAccessor);
    }

    public ValueTask<QuotaCheckResult> CheckAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        => _meter.DecideAsync(tenantId, resource, amount, commit: false, ct);

    public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        => _meter.DecideAsync(tenantId, resource, amount, commit: true, ct);

    public ValueTask<long> RecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        => _meter.AdjustAsync(tenantId, resource, amount, ct);

    public ValueTask<long> GetCurrentAsync(
        string tenantId, QuotaResource resource, CancellationToken ct = default)
        => _meter.CurrentAsync(tenantId, resource, ct);

    public ValueTask<long> GetForPeriodAsync(
        string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default)
        => _meter.HistoryAsync(tenantId, resource, year, month, ct);

    async ValueTask<long> IQuotaCounters.ReadAsync(QuotaCounter counter, bool forAdmission, CancellationToken ct)
    {
        var raw = await _redis.GetDatabase().StringGetAsync(_prefix + counter.Key)
            .WaitAsync(ct).ConfigureAwait(false);
        if (raw.IsNull)
        {
            return 0;
        }

        string text = raw.ToString();
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long usage)
            && string.Equals(text, usage.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
        {
            return usage;
        }

        InvalidCounter(_logger, counter.Resource, null);
        if (forAdmission)
        {
            throw new InvalidDataException("Cannot check an invalid quota balance.");
        }

        // Legacy reporting treats malformed data as absent. Admission must fail closed.
        return 0;
    }

    async ValueTask<CounterDecision> IQuotaCounters.ApplyAsync(
        QuotaCounter counter, long amount, long limit, CancellationToken ct)
    {
        RedisValue ceiling = limit == long.MaxValue ? RedisValue.EmptyString : limit;
        RedisValue expires = counter.ResetAtUtc is { } reset
            ? reset.AddDays(_retentionDays).ToUnixTimeSeconds()
            : RedisValue.EmptyString;
        var database = _redis.GetDatabase();
        ct.ThrowIfCancellationRequested();

        // Cancellation after dispatch cannot tell us if the server committed. Observe
        // the outcome without issuing a second write or a speculative compensation.
        var reply = await database.ScriptEvaluateAsync(
            ApplyCharge, [_prefix + counter.Key], [amount, ceiling, expires]).ConfigureAwait(false);
        if ((RedisResult[]?)reply is not [var status, var balance])
        {
            throw new InvalidDataException("Unexpected quota reply.");
        }

        switch ((int)status)
        {
            case 1:
                return new(true, (long)balance);
            case 0 when limit != long.MaxValue:
                return new(false, (long)balance);
            case -1:
                throw new OverflowException("The quota adjustment exceeds signed 64-bit capacity.");
            case -2:
                InvalidCounter(_logger, counter.Resource, null);
                throw new InvalidDataException("Cannot adjust an invalid quota balance.");
            default:
                throw new InvalidDataException("Unexpected quota decision.");
        }
    }

    // Redis Lua represents numbers as doubles. Keep whole balances as decimal strings
    // and add or subtract at most 19 digits. The only mutation is the final SET, so
    // an invalid value, overflow or expiry error cannot leave an intermediate charge.
    private const string ApplyCharge = """
        local current = redis.call('GET', KEYS[1]) or '0'
        local delta, limit, expiry = ARGV[1], ARGV[2], ARGV[3]

        local function greater(a, b)
            return #a > #b or (#a == #b and a > b)
        end

        local function parts(value)
            if value:sub(1, 1) == '-' then return true, value:sub(2) end
            return false, value
        end

        local function outOfRange(negative, magnitude)
            return greater(magnitude, negative and '9223372036854775808' or '9223372036854775807')
        end

        if #current > 20 then return {-2, '0'} end
        local negative, left = parts(current)
        if #left == 0 or left:find('[^0-9]') or
           (left:sub(1, 1) == '0' and current ~= '0') or outOfRange(negative, left) then
            return {-2, '0'}
        end

        local subtract, right = parts(delta)
        local direction = negative == subtract and 1 or -1
        if greater(right, left) then
            left, right = right, left
            negative = subtract
        end

        local digits, j, carry = {}, #right, 0
        for i = #left, 1, -1 do
            local n = left:byte(i) - 48 + carry
            if j > 0 then
                n = n + direction * (right:byte(j) - 48)
                j = j - 1
            end
            if n < 0 then
                carry, n = -1, n + 10
            elseif n > 9 then
                carry, n = 1, n - 10
            else
                carry = 0
            end
            digits[i] = string.char(n + 48)
        end

        local magnitude = table.concat(digits)
        if carry == 1 then magnitude = '1' .. magnitude end
        magnitude = magnitude:gsub('^0+', '')
        if magnitude == '' then negative, magnitude = false, '0' end
        if limit ~= '' and not negative and greater(magnitude, limit) then return {0, current} end
        if outOfRange(negative, magnitude) then return {-1, '0'} end

        local updated = negative and '-' .. magnitude or magnitude
        local result = {1, updated}
        if expiry == '' then
            redis.call('SET', KEYS[1], updated, 'KEEPTTL')
        else
            redis.call('SET', KEYS[1], updated, 'EXAT', expiry)
        end
        return result
        """;
}
