// This file is used by Code Analysis to maintain SuppressMessage
// attributes that are applied to this project.
// Project-level suppressions either have no target or are given
// a specific target and scoped to a namespace, type, member, etc.

using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task", Justification = "Can potentially break testing", Scope = "member", Target = "~M:InventoryAggregation.Tests.Benchmarks.PagedFetchBenchmarks.FetchAllPages~System.Threading.Tasks.Task{System.Int32}")]
[assembly: SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "can only pass strings here, so the Uri overload can't be used.", Scope = "member", Target = "~M:InventoryAggregation.Tests.Endpoints.InventoryEndpointTests.GetCategoriesWithInvalidQueryParametersReturns400ProblemDetails(System.String)~System.Threading.Tasks.Task")]
[assembly: SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "can only pass strings here, so the Uri overload can't be used.", Scope = "member", Target = "~M:InventoryAggregation.Tests.Configuration.InventoryApiOptionsValidatorTests.ValidateAllowsPlainHttpForLoopbackHosts(System.String)")]
[assembly: SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task", Justification = "It's a helper, not a test method, so xUnit1030 doesn't apply", Scope = "member", Target = "~M:InventoryAggregation.Tests.Support.FakePageClient.GetPageAsync(System.Int32,System.Int32,System.Threading.CancellationToken)~System.Threading.Tasks.Task{InventoryAggregation.Api.Inventory.InventoryPage}")]
[assembly: SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "ASP.NET Core creates TestAuthHandler through AddScheme<>", Scope = "type", Target = "~T:InventoryAggregation.Tests.Endpoints.ApiFactory")]
[assembly: SuppressMessage("Maintainability", "CA1812:Consider making public types internal", Justification = "ASP.NET Core creates TestAuthHandler through AddScheme<>", Scope = "type", Target = "~T:InventoryAggregation.Tests.Endpoints.ApiFactory.TestAuthHandler")]
