using System;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GhaylStack.Framework.Jobs.Services;

namespace GhaylStack.DbMigrator;

internal sealed class NoOpJobService : IJobService
{
    public bool Delete(string jobId) => throw Unsupported();
    public bool Delete(string jobId, string fromState) => throw Unsupported();

    public string Enqueue(Expression<Action> methodCall) => throw Unsupported();
    public string Enqueue(Expression<Func<Task>> methodCall) => throw Unsupported();
    public string Enqueue(string queue, Expression<Func<Task>> methodCall) => throw Unsupported();
    public string Enqueue<T>(Expression<Action<T>> methodCall) => throw Unsupported();
    public string Enqueue<T>(Expression<Func<T, Task>> methodCall) => throw Unsupported();

    public bool Requeue(string jobId) => throw Unsupported();
    public bool Requeue(string jobId, string fromState) => throw Unsupported();

    public string Schedule(Expression<Action> methodCall, TimeSpan delay) => throw Unsupported();
    public string Schedule(Expression<Func<Task>> methodCall, TimeSpan delay) => throw Unsupported();
    public string Schedule<T>(Expression<Action<T>> methodCall, TimeSpan delay) => throw Unsupported();
    public string Schedule<T>(Expression<Func<T, Task>> methodCall, TimeSpan delay) => throw Unsupported();

    public string Schedule(Expression<Action> methodCall, DateTimeOffset enqueueAt) => throw Unsupported();
    public string Schedule(Expression<Func<Task>> methodCall, DateTimeOffset enqueueAt) => throw Unsupported();
    public string Schedule<T>(Expression<Action<T>> methodCall, DateTimeOffset enqueueAt) => throw Unsupported();
    public string Schedule<T>(Expression<Func<T, Task>> methodCall, DateTimeOffset enqueueAt) => throw Unsupported();

    private static InvalidOperationException Unsupported([CallerMemberName] string operation = "") =>
        new(MigratorText.Select(
            $"Job operation {operation} is unavailable in the database migrator.",
            $"عملية المهام {operation} غير متاحة في أداة ترحيل قاعدة البيانات."));
}
