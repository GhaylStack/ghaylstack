using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Features.v1.Channels.AddChannelMembers;
using GhaylStack.Modules.Chat.Features.v1.Channels.ListMyChannels;
using GhaylStack.Modules.Chat.Features.v1.Channels.MarkChannelRead;
using GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember;
using GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.ListChannelMessages;
using GhaylStack.Modules.Chat.Features.v1.Messages.ListMessageReplies;
using GhaylStack.Modules.Chat.Features.v1.Reactions.AddReaction;
using GhaylStack.Modules.Chat.Features.v1.Reactions.RemoveReaction;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Chat.Tests.Acceptance;

public sealed class ChatValidationContractTests
{
    private static readonly Guid Key = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Other = new("ffffffff-ffff-ffff-ffff-ffffffffffff");
    private static readonly string Blank65 = new(' ', 65);
    private static readonly string Blank32769 = new(' ', 32769);

    [Fact]
    public void Public_types_and_scoped_discovery_preserve_the_nine_request_contracts()
    {
        var services = new ServiceCollection();
        services.AddValidatorsFromAssemblyContaining<AddChannelMembersCommandValidator>();
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Inspect<AddChannelMembersCommand, AddChannelMembersCommandValidator, Unit>(
            ["ChannelId", "UserIds"], ["ChannelId", "UserIds", "UserIds"]);
        Inspect<ListMyChannelsQuery, ListMyChannelsQueryValidator, ReadOnlyCollection<ChannelDto>>(
            ["Page", "PageSize"], ["Page", "PageSize"]);
        Inspect<MarkChannelReadCommand, MarkChannelReadCommandValidator, Unit>(
            ["ChannelId", "MessageId"], ["ChannelId", "MessageId"]);
        Inspect<RemoveChannelMemberCommand, RemoveChannelMemberCommandValidator, Unit>(
            ["ChannelId", "UserId"], ["ChannelId", "UserId"]);
        Inspect<EditMessageCommand, EditMessageCommandValidator, Unit>(
            ["MessageId", "Body"], ["MessageId", "Body"]);
        Inspect<ListChannelMessagesQuery, ListChannelMessagesQueryValidator, ReadOnlyCollection<MessageDto>>(
            ["ChannelId", "Before", "PageSize"], ["ChannelId", "PageSize"]);
        Inspect<ListMessageRepliesQuery, ListMessageRepliesQueryValidator, ReadOnlyCollection<MessageDto>>(
            ["ParentMessageId", "Before", "PageSize"], ["ParentMessageId", "PageSize"]);
        Inspect<AddReactionCommand, AddReactionCommandValidator, Unit>(
            ["MessageId", "Emoji"], ["MessageId", "Emoji"]);
        Inspect<RemoveReactionCommand, RemoveReactionCommandValidator, Unit>(
            ["MessageId", "Emoji"], ["MessageId", "Emoji"]);

        void Inspect<T, TValidator, TResponse>(string[] parameters, string[] fields)
            where T : class, IMessage
            where TValidator : AbstractValidator<T>, new()
        {
            var model = typeof(T);
            var type = typeof(TValidator);
            Assert.Equal("GhaylStack.Modules.Chat", type.Assembly.GetName().Name);
            Assert.Equal("GhaylStack.Modules.Chat.Contracts", model.Assembly.GetName().Name);
            Assert.True(type.IsPublic && type.IsSealed && model.IsPublic && model.IsSealed);
            Assert.Equal(typeof(AbstractValidator<T>), type.BaseType);
            Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
            const BindingFlags declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public;
            Assert.Empty(type.GetMethods(declared));
            Assert.Empty(type.GetProperties(declared));
            Assert.Empty(type.GetNestedTypes());
            Assert.Contains(model.GetInterfaces(), i => i.Namespace == "Mediator" &&
                i.GenericTypeArguments.SequenceEqual([typeof(TResponse)]));
            var args = Assert.Single(model.GetConstructors()).GetParameters();
            Assert.Equal(parameters, args.Select(p => p.Name));
            foreach (var arg in args)
            {
                var expectedType = arg.Name switch
                {
                    "Page" or "PageSize" => typeof(int),
                    "Before" => typeof(Guid?),
                    "UserIds" => typeof(IReadOnlyList<string>),
                    "Body" or "Emoji" or "UserId" => typeof(string),
                    _ => typeof(Guid)
                };
                Assert.Equal(expectedType, arg.ParameterType);
                Assert.Equal(arg.Name is "Page" or "PageSize", arg.HasDefaultValue);
                if (arg.HasDefaultValue)
                {
                    Assert.Equal(arg.Name == "Page" ? 1 : 50, arg.DefaultValue);
                }
            }

            var resolved = first.ServiceProvider.GetRequiredService<IValidator<T>>();
            var validator = Assert.IsType<TValidator>(resolved);
            Assert.Same(validator, first.ServiceProvider.GetRequiredService<IValidator<T>>());
            Assert.NotSame(validator, second.ServiceProvider.GetRequiredService<IValidator<T>>());
            Assert.Equal(fields, validator.CreateDescriptor().Rules.Select(rule => rule.PropertyName));
            Assert.Equal(CascadeMode.Continue, validator.ClassLevelCascadeMode);
            Assert.Equal(CascadeMode.Continue, validator.RuleLevelCascadeMode);
            Assert.Throws<InvalidOperationException>(() => validator.Validate((T)null!));
        }
    }

    [Fact]
    public Task Member_errors_preserve_sparse_indices_and_native_messages()
    {
        var longId = new string('a', 65);
        return Exercise(new AddChannelMembersCommandValidator(),
            new AddChannelMembersCommand(Key, [" x ", " x "]),
            new AddChannelMembersCommand(Guid.Empty, [null!, "ok", Blank65, longId]),
            new("ChannelId", Guid.Empty), new("UserIds", null, Required, 0),
            new("UserIds", Blank65, Required, 2), new("UserIds", Blank65, Maximum, 2),
            new("UserIds", longId, Maximum, 3));
    }

    [Fact]
    public Task Page_and_page_size_have_distinct_failure_metadata() =>
        Exercise(new ListMyChannelsQueryValidator(), new ListMyChannelsQuery(), new ListMyChannelsQuery(0, 201),
            new("Page", 0, FirstPage), new("PageSize", 201, PageRange));

    [Fact]
    public Task Mark_read_reports_the_two_identifiers_in_order() =>
        Exercise(new MarkChannelReadCommandValidator(), new MarkChannelReadCommand(Key, Key),
            new MarkChannelReadCommand(Guid.Empty, Guid.Empty), new("ChannelId", Guid.Empty), new("MessageId", Guid.Empty));

    [Fact]
    public Task Removal_keeps_user_ids_as_raw_text() =>
        Exercise(new RemoveChannelMemberCommandValidator(), new RemoveChannelMemberCommand(Key, " س e\u0301 "),
            new RemoveChannelMemberCommand(Guid.Empty, Blank65),
            new("ChannelId", Guid.Empty), new("UserId", Blank65), new("UserId", Blank65, Maximum));

    [Fact]
    public Task Body_failures_retain_whitespace_and_full_raw_length() =>
        Exercise(new EditMessageCommandValidator(), new EditMessageCommand(Key, "  س e\u0301 "),
            new EditMessageCommand(Guid.Empty, Blank32769),
            new("MessageId", Guid.Empty), new("Body", Blank32769), new("Body", Blank32769, Maximum));

    [Fact]
    public Task Message_query_ignores_the_cursor_even_on_failure() =>
        Exercise(new ListChannelMessagesQueryValidator(), new ListChannelMessagesQuery(Key, null),
            new ListChannelMessagesQuery(Guid.Empty, Guid.Empty, 0),
            new("ChannelId", Guid.Empty), new("PageSize", 0, PageRange));

    [Fact]
    public Task Reply_query_retains_parent_path_and_ignores_the_cursor() =>
        Exercise(new ListMessageRepliesQueryValidator(), new ListMessageRepliesQuery(Key, Other),
            new ListMessageRepliesQuery(Guid.Empty, Guid.Empty, 201),
            new("ParentMessageId", Guid.Empty), new("PageSize", 201, PageRange));

    [Fact]
    public Task Adding_a_reaction_accepts_plain_text_and_orders_failures() =>
        Exercise(new AddReactionCommandValidator(), new AddReactionCommand(Key, "plain text"),
            new AddReactionCommand(Guid.Empty, Blank65),
            new("MessageId", Guid.Empty), new("Emoji", Blank65), new("Emoji", Blank65, Maximum));

    [Fact]
    public Task Removing_a_reaction_keeps_the_supplied_route_value() =>
        Exercise(new RemoveReactionCommandValidator(), new RemoveReactionCommand(Key, "%20"),
            new RemoveReactionCommand(Guid.Empty, Blank65),
            new("MessageId", Guid.Empty), new("Emoji", Blank65), new("Emoji", Blank65, Maximum));

    private static async Task Exercise<T>(AbstractValidator<T> validator, T valid, T invalid, params Failure[] expected)
        where T : class
    {
        var formatting = CultureInfo.CurrentCulture;
        var language = CultureInfo.CurrentUICulture;
        var token = TestContext.Current.CancellationToken;
        var originalValid = Snapshot(valid);
        var originalInvalid = Snapshot(invalid);
        try
        {
            foreach (var name in new[] { "en-US", "ar-OM" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                Check(validator, invalid, expected);
                Verify(await validator.ValidateAsync(invalid, token).ConfigureAwait(true), expected);
                CheckSelection(validator, invalid, expected);
                Check(validator, valid);
                Verify(await validator.ValidateAsync(valid, token).ConfigureAwait(true));
            }

            CheckCascade(validator, invalid, expected);
            using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
            await cancelled.CancelAsync().ConfigureAwait(true);
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => validator.ValidateAsync(invalid, cancelled.Token)).ConfigureAwait(true);
            Assert.Equal(cancelled.Token, error.CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync((T)null!, token)).ConfigureAwait(true);
            Verify(await validator.ValidateAsync(valid, token).ConfigureAwait(true));
            Assert.Equal(originalValid, Snapshot(valid));
            Assert.Equal(originalInvalid, Snapshot(invalid));
        }
        finally
        {
            CultureInfo.CurrentCulture = formatting;
            CultureInfo.CurrentUICulture = language;
        }
    }

    private static object?[] Snapshot<T>(T request) =>
        typeof(T).GetProperties().Select(p => p.GetValue(request) is IReadOnlyList<string> items
            ? items.ToArray() : p.GetValue(request)).ToArray();

    private static void CheckSelection<T>(IValidator<T> validator, T request, Failure[] expected)
    {
        var fields = typeof(T).GetProperties().Select(p => p.Name).Reverse().ToArray();
        foreach (var field in fields)
        {
            Verify(validator.Validate(request, options => options.IncludeProperties(field)),
                expected.Where(e => e.Field == field).ToArray());
        }

        Verify(validator.Validate(request, options => options.IncludeProperties(fields)), expected);
    }

    [Fact]
    public void A_missing_collection_differs_from_an_empty_one_and_both_are_selectable()
    {
        var validator = new AddChannelMembersCommandValidator();
        var absent = new AddChannelMembersCommand(Guid.Empty, null!);
        Failure[] missing =
        [
            new("ChannelId", Guid.Empty), new("UserIds", null, Present), new("UserIds", null)
        ];
        Check(validator, absent, missing);
        CheckSelection(validator, absent, missing);
        string[] empty = [];
        var emptyRequest = new AddChannelMembersCommand(Key, empty);
        Failure[] emptyFailure = [new("UserIds", empty)];
        Check(validator, emptyRequest, emptyFailure);
        CheckSelection(validator, emptyRequest, emptyFailure);
        Check(validator, new AddChannelMembersCommand(Guid.Empty, [" "]),
            new("ChannelId", Guid.Empty), new("UserIds", " ", Required, 0));
        var exact = new string('x', 64);
        Check(validator, new AddChannelMembersCommand(Key, [exact, exact]));
        var duplicates = Enumerable.Repeat("  س user  ", 2049).ToList();
        var copy = duplicates.ToArray();
        var valid = new AddChannelMembersCommand(Key, duplicates);
        Check(validator, valid);
        Assert.Same(duplicates, valid.UserIds);
        Assert.Equal(copy, valid.UserIds);
    }

    [Fact]
    public Task Missing_member_collection_reports_both_failures_in_both_cultures() =>
        Exercise(new AddChannelMembersCommandValidator(), new AddChannelMembersCommand(Key, ["ok"]),
            new AddChannelMembersCommand(Guid.Empty, null!),
            new("ChannelId", Guid.Empty), new("UserIds", null, Present), new("UserIds", null));

    [Fact]
    public async Task Skipped_and_cancelled_requests_do_not_enumerate_members_or_poison_subsequent_calls()
    {
        var validator = new AddChannelMembersCommandValidator();
        var members = new ObservedList(["ok", " "]);
        var request = new AddChannelMembersCommand(Guid.Empty, members);
        var selected = ValidationContext<AddChannelMembersCommand>.CreateWithOptions(request,
            options => options.IncludeProperties(x => x.ChannelId));
        var token = TestContext.Current.CancellationToken;
        var first = await validator.ValidateAsync(selected, token);
        Assert.Equal(-1, members.LastIndex);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancelled.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(request, cancelled.Token));
        Assert.Equal(cancelled.Token, error.CancellationToken);
        Assert.Equal(-1, members.LastIndex);
        Verify(await validator.ValidateAsync(request, token),
            new("ChannelId", Guid.Empty), new("UserIds", " ", Required, 1));
        Assert.Equal(1, members.LastIndex);
        Verify(first, new Failure("ChannelId", Guid.Empty));
    }

    [Theory]
    [InlineData(int.MinValue, false)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(int.MaxValue, true)]
    public void Channel_page_has_no_upper_bound_and_precedes_size(int page, bool valid)
    {
        var validator = new ListMyChannelsQueryValidator();
        foreach (var (size, allowed) in Sizes())
        {
            var expected = new List<Failure>();
            if (!valid)
            {
                expected.Add(new("Page", page, FirstPage));
            }

            if (!allowed)
            {
                expected.Add(new("PageSize", size, PageRange));
            }

            Check(validator, new ListMyChannelsQuery(page, size), expected.ToArray());
        }
    }

    [Fact]
    public void Cursors_never_change_message_or_reply_validation()
    {
        var messages = new ListChannelMessagesQueryValidator();
        var replies = new ListMessageRepliesQueryValidator();
        foreach (var before in new Guid?[] { null, Guid.Empty, Key, Other })
        {
            foreach (var (size, allowed) in Sizes())
            {
                Failure[] errors = allowed ? [] : [new("PageSize", size, PageRange)];
                Check(messages, new ListChannelMessagesQuery(Key, before, size), errors);
                Check(replies, new ListMessageRepliesQuery(Key, before, size), errors);
                Check(messages, new ListChannelMessagesQuery(Guid.Empty, before, size),
                    [new("ChannelId", Guid.Empty), .. errors]);
                Check(replies, new ListMessageRepliesQuery(Guid.Empty, before, size),
                    [new("ParentMessageId", Guid.Empty), .. errors]);
            }
        }
    }

    private static (int Size, bool Allowed)[] Sizes() =>
    [
        (int.MinValue, false), (-1, false), (0, false), (1, true), (50, true),
        (100, true), (101, true), (200, true), (201, false), (int.MaxValue, false)
    ];

    [Fact]
    public void Read_markers_do_not_compare_channel_and_message_keys()
    {
        var validator = new MarkChannelReadCommandValidator();
        Check(validator, new MarkChannelReadCommand(Guid.Empty, Guid.Empty),
            new("ChannelId", Guid.Empty), new("MessageId", Guid.Empty));
        Check(validator, new MarkChannelReadCommand(Key, Guid.Empty), new Failure("MessageId", Guid.Empty));
        Check(validator, new MarkChannelReadCommand(Guid.Empty, Other), new Failure("ChannelId", Guid.Empty));
        Check(validator, new MarkChannelReadCommand(Key, Key));
        Check(validator, new MarkChannelReadCommand(Key, Other));
    }

    [Fact]
    public void Member_ids_count_raw_utf16_including_items_after_valid_entries() =>
        TextLimits(new AddChannelMembersCommandValidator(),
            text => new AddChannelMembersCommand(Key, ["first", text]), "UserIds", 64, 1);

    [Fact]
    public void Removed_member_ids_count_raw_utf16() =>
        TextLimits(new RemoveChannelMemberCommandValidator(),
            text => new RemoveChannelMemberCommand(Key, text), "UserId", 64);

    [Fact]
    public void Edits_count_raw_utf16() =>
        TextLimits(new EditMessageCommandValidator(), text => new EditMessageCommand(Key, text), "Body", 32768);

    [Fact]
    public void Added_reactions_count_raw_utf16() =>
        TextLimits(new AddReactionCommandValidator(), text => new AddReactionCommand(Key, text), "Emoji", 64);

    [Fact]
    public void Removed_reactions_count_raw_utf16() =>
        TextLimits(new RemoveReactionCommandValidator(), text => new RemoveReactionCommand(Key, text), "Emoji", 64);

    private static void TextLimits<T>(
        AbstractValidator<T> validator, Func<string, T> request, string field, int limit, int? index = null)
    {
        foreach (var blank in new[] { null, "", " \r\n\t\u00a0\u2007\u202f\u3000", new string(' ', limit) })
        {
            Check(validator, request(blank!), new Failure(field, blank, Required, index));
        }

        var spaces = new string(' ', limit + 1);
        Check(validator, request(spaces), new(field, spaces, Required, index), new(field, spaces, Maximum, index));
        Check(validator, request("plain text"));
        Check(validator, request("\u200d"));
        Check(validator, request(new string('x', limit - 1)));
        foreach (var suffix in new[] { "x", "سe\u0301", " \u200d ", "\ud800", "\udc00", "🧪" })
        {
            var exact = new string('a', limit - suffix.Length) + suffix;
            Check(validator, request(exact));
            var over = " " + exact;
            Check(validator, request(over), new Failure(field, over, Maximum, index));
        }

        var supplementary = string.Concat(Enumerable.Repeat("🧪", limit / 2));
        Check(validator, request(supplementary));
        Check(validator, request(supplementary + "a"), new Failure(field, supplementary + "a", Maximum, index));
    }

    private static void CheckCascade<T>(AbstractValidator<T> validator, T request, Failure[] expected)
    {
        var firstGroup = expected.TakeWhile(e => e.Field == expected[0].Field).ToArray();
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Check(validator, request, firstGroup);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        Check(validator, request, expected.DistinctBy(e => e.Field).ToArray());
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Check(validator, request, expected[0]);
        validator.RuleLevelCascadeMode = CascadeMode.Continue;
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
    }

    [Theory]
    [InlineData(CascadeMode.Continue, CascadeMode.Continue)]
    [InlineData(CascadeMode.Stop, CascadeMode.Continue)]
    [InlineData(CascadeMode.Continue, CascadeMode.Stop)]
    [InlineData(CascadeMode.Stop, CascadeMode.Stop)]
    public void Collection_cascade_controls_which_elements_are_visited(CascadeMode classes, CascadeMode rules)
    {
        var validator = new AddChannelMembersCommandValidator
        {
            ClassLevelCascadeMode = classes,
            RuleLevelCascadeMode = rules
        };
        Failure[] absent = rules == CascadeMode.Stop
            ? [new("UserIds", null, Present)]
            : [new("UserIds", null, Present), new("UserIds", null)];
        Check(validator, new AddChannelMembersCommand(Key, null!), absent);
        var spaces = new string(' ', 65);
        Failure[] items = rules == CascadeMode.Stop
            ? [new("UserIds", spaces, Required, 1)]
            : [new("UserIds", spaces, Required, 1), new("UserIds", spaces, Maximum, 1),
                new("UserIds", null, Required, 2)];
        var visited = new ObservedList(["ok", spaces, null!]);
        Check(validator, new AddChannelMembersCommand(Key, visited), items);
        Assert.Equal(rules == CascadeMode.Stop ? 1 : 2, visited.LastIndex);
        var afterInvalidKey = new ObservedList(["ok", spaces, null!]);
        Failure[] key = [new("ChannelId", Guid.Empty)];
        Check(validator, new AddChannelMembersCommand(Guid.Empty, afterInvalidKey),
            classes == CascadeMode.Stop ? key : [.. key, .. items]);
        Assert.Equal(classes == CascadeMode.Stop ? -1 : visited.LastIndex, afterInvalidKey.LastIndex);
    }

    private sealed class ObservedList(string[] values) : IReadOnlyList<string>
    {
        public int LastIndex { get; private set; } = -1;
        public int Count => values.Length;

        public string this[int index]
        {
            get
            {
                LastIndex = Math.Max(LastIndex, index);
                return values[index];
            }
        }

        public IEnumerator<string> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public async Task Mediator_collects_failures_in_registration_order_and_skips_the_handler()
    {
        var first = new AddChannelMembersCommandValidator { ClassLevelCascadeMode = CascadeMode.Stop };
        var second = new AddChannelMembersCommandValidator();
        var behavior = new ValidationBehavior<AddChannelMembersCommand, Unit>([first, second]);
        var invalid = new AddChannelMembersCommand(Guid.Empty, ["valid", null!]);
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            behavior.Handle(invalid, Unreachable, TestContext.Current.CancellationToken).AsTask());
        VerifyErrors(error.Errors.ToList(), new("ChannelId", Guid.Empty),
            new("ChannelId", Guid.Empty), new("UserIds", null, Required, 1));
    }

    [Fact]
    public async Task Mediator_forwards_the_original_message_and_token_on_success_or_with_no_registrations()
    {
        var token = TestContext.Current.CancellationToken;
        var valid = new AddChannelMembersCommand(Key, [" x ", " x "]);
        var invalid = new AddChannelMembersCommand(Guid.Empty, null!);
        var calls = new List<(AddChannelMembersCommand Request, CancellationToken Token)>();
        var checkedPipeline = new ValidationBehavior<AddChannelMembersCommand, Unit>([new AddChannelMembersCommandValidator()]);
        var noValidators = new ValidationBehavior<AddChannelMembersCommand, Unit>([]);
        await checkedPipeline.Handle(valid, Capture, token).AsTask();
        await noValidators.Handle(invalid, Capture, token).AsTask();
        Assert.Equal(2, calls.Count);
        Assert.Same(valid, calls[0].Request);
        Assert.Same(invalid, calls[1].Request);
        Assert.All(calls, call => Assert.Equal(token, call.Token));

        ValueTask<Unit> Capture(AddChannelMembersCommand message, CancellationToken supplied)
        {
            calls.Add((message, supplied));
            return ValueTask.FromResult(default(Unit));
        }
    }

    [Fact]
    public async Task Mediator_propagates_cancellation_before_and_after_validation_and_validator_errors()
    {
        var token = TestContext.Current.CancellationToken;
        var valid = new AddChannelMembersCommand(Key, [" x "]);
        var sentinel = new InvalidOperationException("Synthetic validator failure");
        var throwing = new InlineValidator<AddChannelMembersCommand>();
        throwing.RuleFor(x => x.ChannelId).Custom((_, _) => throw sentinel);
        var pipeline = new ValidationBehavior<AddChannelMembersCommand, Unit>([throwing]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pipeline.Handle(valid, Unreachable, token).AsTask());
        Assert.Same(sentinel, error);

        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cancelDuringValidation = new InlineValidator<AddChannelMembersCommand>();
        cancelDuringValidation.RuleFor(x => x.ChannelId).CustomAsync(async (_, _, supplied) =>
        {
            Assert.Equal(cancelled.Token, supplied);
            await cancelled.CancelAsync().ConfigureAwait(true);
        });
        var interrupt = new ValidationBehavior<AddChannelMembersCommand, Unit>([cancelDuringValidation]);
        var after = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            interrupt.Handle(valid, Unreachable, cancelled.Token).AsTask());
        Assert.Equal(cancelled.Token, after.CancellationToken);
        var preCancelled = new ValidationBehavior<AddChannelMembersCommand, Unit>([throwing]);
        var before = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            preCancelled.Handle(valid, Unreachable, cancelled.Token).AsTask());
        Assert.Equal(cancelled.Token, before.CancellationToken);
    }

    private static ValueTask<Unit> Unreachable(AddChannelMembersCommand request, CancellationToken token) =>
        throw new InvalidOperationException("Rejected messages cannot reach the handler.");

    private const string Required = "NotEmptyValidator";
    private const string Present = "NotNullValidator";
    private const string Maximum = "MaximumLengthValidator";
    private const string FirstPage = "GreaterThanOrEqualValidator";
    private const string PageRange = "InclusiveBetweenValidator";

    private sealed record Failure(string Field, object? Value, string Code = Required, int? Index = null)
    {
        public string Path => Index.HasValue ? $"{Field}[{Index}]" : Field;

        public Dictionary<string, object?> Arguments()
        {
            var label = Field switch
            {
                "ChannelId" => "Channel Id",
                "MessageId" => "Message Id",
                "ParentMessageId" => "Parent Message Id",
                "PageSize" => "Page Size",
                "UserId" => "User Id",
                "UserIds" => "User Ids",
                _ => Field
            };
            var args = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["PropertyName"] = label,
                ["PropertyPath"] = Path,
                ["PropertyValue"] = Value
            };
            if (Index.HasValue)
            {
                args["CollectionIndex"] = Index.Value;
            }

            switch (Code)
            {
                case Maximum:
                    args["MinLength"] = 0;
                    args["MaxLength"] = Field == "Body" ? 32768 : 64;
                    args["TotalLength"] = Assert.IsType<string>(Value).Length;
                    break;
                case FirstPage:
                    args["ComparisonValue"] = 1;
                    args["ComparisonProperty"] = string.Empty;
                    break;
                case PageRange:
                    args["From"] = 1;
                    args["To"] = 200;
                    break;
            }

            return args;
        }
    }

    // The expectations come from the contract. Only native translation and formatting come from the library.
    private static void VerifyErrors(List<ValidationFailure> actual, params Failure[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            var spec = expected[i];
            var error = actual[i];
            Assert.Equal(spec.Path, error.PropertyName);
            Assert.Equal(spec.Code, error.ErrorCode);
            Assert.Equal(Severity.Error, error.Severity);
            Assert.Null(error.CustomState);
            Assert.Equal(spec.Value, error.AttemptedValue);
            if (spec.Value is IReadOnlyList<string>)
            {
                Assert.Same(spec.Value, error.AttemptedValue);
            }

            var arguments = spec.Arguments();
            var formatter = ValidatorOptions.Global.MessageFormatterFactory();
            Assert.Equal(arguments.Count, error.FormattedMessagePlaceholderValues.Count);
            foreach (var (name, value) in arguments)
            {
                Assert.True(error.FormattedMessagePlaceholderValues.TryGetValue(name, out var found), name);
                Assert.Equal(value, found);
                formatter.AppendArgument(name, value);
            }

            var template = ValidatorOptions.Global.LanguageManager.GetString(spec.Code, CultureInfo.CurrentUICulture);
            Assert.Equal(formatter.BuildMessage(template), error.ErrorMessage);
        }
    }

    private static void Verify(ValidationResult result, params Failure[] expected)
    {
        Assert.Equal(expected.Length == 0, result.IsValid);
        VerifyErrors(result.Errors, expected);
    }

    private static void Check<T>(AbstractValidator<T> validator, T request, params Failure[] expected) =>
        Verify(validator.Validate(request), expected);
}
