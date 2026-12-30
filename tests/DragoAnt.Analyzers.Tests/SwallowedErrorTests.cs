namespace DragoAnt.Analyzers.Tests;

public sealed class SwallowedErrorTests
{
    [Theory]
    [InlineData("{|DA0003:catch (Exception)|} { return null; }")]
    [InlineData("{|DA0003:catch (Exception error)|} { return null; }")]
    [InlineData("{|DA0003:catch|} { return null; }")]
    [InlineData("{|DA0003:catch|} { }")]
    [InlineData("{|DA0003:catch|} { ; }")]
    [InlineData("{|DA0003:catch|} { found = null; }")]
    [InlineData("{|DA0003:catch|} { return default; }")]
    [InlineData("{|DA0003:catch|} { return default(string)!; }")]
    [InlineData("{|DA0003:catch|} { return \"\"; }")]
    [InlineData("{|DA0003:catch|} { return string.Empty; }")]
    [InlineData("{|DA0003:catch|} { /* ---- */ return null; }")]
    [InlineData("catch (OperationCanceledException) { throw; } {|DA0003:catch (Exception)|} { return null; }")]
    public Task An_error_without_a_trace_is_reported(string caught) => Verify(InLoad(caught));

    [Theory]
    [InlineData("catch (Exception) { throw; }")]
    [InlineData("catch (Exception error) { throw new InvalidOperationException(\"No cart\", error); }")]
    [InlineData("catch (Exception error) { return error.Message; }")]
    [InlineData("catch (Exception error) { Console.WriteLine(error); return null; }")]
    [InlineData("catch { failures++; return null; }")]
    [InlineData("catch { failed = true; }")]
    [InlineData("catch { return \"unknown\"; }")]
    [InlineData("catch { return Backup(); }")]
    [InlineData("catch { return Text.Empty(\"no cart\"); }")]
    [InlineData("catch (Exception error) when (error is FormatException) { return null; }")]
    [InlineData("catch when (failed) { return null; }")]
    [InlineData("catch (FormatException) { return null; }")]
    [InlineData("catch (OperationCanceledException) { return null; }")]
    [InlineData("catch { /* WHY: without a cart the shop shows the start page */ return null; }")]
    [InlineData("catch { } // a broken cart is an empty cart\n")]
    [InlineData("catch { return 5.ToString(); }")]
    [InlineData("catch { return \"null\"; }")]
    [InlineData("catch { return \"default\"; }")]
    [InlineData("catch // a broken cart is an empty cart\n{ return null; }")]
    public Task An_error_somebody_can_see_is_fine(string caught) => Verify(InLoad(caught));

    [Theory]
    [InlineData("string? TryLoad() { try { return Load(); } catch { return null; } }")]
    [InlineData("void Stop() { try { reader.Dispose(); } catch { } }")]
    [InlineData("void Stop() { try { reader?.Close(); reader.Dispose(); } catch (Exception) { } }")]
    [InlineData("async Task Stop(IAsyncDisposable one) { try { await one.DisposeAsync().ConfigureAwait(false); } catch { } }")]
    [InlineData("void Stop() { try { File.Delete(\"cart.tmp\"); } catch { } }")]
    [InlineData("async Task Stop(Stream one) { try { if (one.CanRead) { await one.DisposeAsync(); } } catch { } }")]
    [InlineData("void Rollback() { try { Load(); } catch { } }")]
    [InlineData("void Dispose() { try { Load(); } catch { } }")]
    [InlineData("~Cart() { try { Load(); } catch { } }")]
    [InlineData("void Stop() { try { Load(); } catch { try { Load(); } catch { } throw; } }")]
    [InlineData("void Stop() { try { Load(); } finally { try { Load(); } catch { } } }")]
    [InlineData("void Stop(Stream one) { try { one.DisposeAsync().AsTask().Wait(); one.DisposeAsync().GetAwaiter().GetResult(); _ = one.DisposeAsync(); } catch { } }")]
    [InlineData("void Stop(Stream one) { try { ((IDisposable)one).Dispose(); (one)?.Close(); } catch { } }")]
    [InlineData("void Stop(Stream one) { try { one?.Dispose(); one = null; } catch { } }")]
    [InlineData("async Task Stop(Stream one) { try { await Task.WhenAll(one.DisposeAsync().AsTask(), one.DisposeAsync().AsTask()); } catch { } }")]
    public Task Try_methods_and_clean_up_are_fine(string member) => Verify(InCart(member));

    [Theory]
    [InlineData("void Fill() { for (var i = 0; i < 5; i++) { try { Load(); } {|DA0003:catch|} { continue; } } }")]
    [InlineData("int[] All() { try { Load(); return [1]; } {|DA0003:catch|} { return []; } }")]
    [InlineData("int[] All() { try { Load(); return [1]; } {|DA0003:catch|} { return Array.Empty<int>(); } }")]
    [InlineData("List<int> All() { try { Load(); return [1]; } {|DA0003:catch|} { return new List<int>(); } }")]
    [InlineData("List<int> All() { try { Load(); return [1]; } {|DA0003:catch|} { return new(); } }")]
    [InlineData("void Drop() { try { Delete(5); } {|DA0003:catch|} { } }")]
    [InlineData("void CancelOrder() { try { Load(); } {|DA0003:catch|} { } }")]
    [InlineData("bool Drop() { try { File.Delete(\"cart.tmp\"); return true; } {|DA0003:catch|} { return false; } }")]
    [InlineData("void Stop() { try { Load(); reader.Dispose(); } {|DA0003:catch|} { } }")]
    [InlineData("string? Name { get { try { return Load(); } {|DA0003:catch|} { return null; } } }")]
    [InlineData("Func<string?> Later() => () => { try { return Load(); } {|DA0003:catch|} { return null; } };")]
    [InlineData("object All() { try { return Load(); } {|DA0003:catch|} { return new object(); } }")]
    [InlineData("double Price() { try { Load(); return 1; } {|DA0003:catch|} { return 0.0; } }")]
    [InlineData("int Price() { try { Load(); return 1; } {|DA0003:catch|} { return 0x0; } }")]
    [InlineData("string Name() { try { return Load(); } {|DA0003:catch|} { return (null!); } }")]
    [InlineData("void Forget(Stream one) { try { one = null; } {|DA0003:catch|} { } }")]
    [InlineData("async Task Save() { try { await Task.WhenAll(SaveAsync(() => reader.Close())); } {|DA0003:catch|} { } }")]
    [InlineData("async Task Save() { try { await SaveAsync(() => reader.Close()); } {|DA0003:catch|} { } }")]
    [InlineData("async Task Save() { try { await SaveAsync(() => { reader.Close(); }); } {|DA0003:catch|} { } }")]
    public Task Other_members_are_reported(string member) => Verify(InCart(member));

    [Theory]
    [InlineData("object All() { try { return Load(); } catch { return new NotFound(); } }")]
    [InlineData("object All() { try { return Load(); } catch { return new NotFound { }; } }")]
    public Task A_named_failure_result_is_a_trace(string member) => Verify(InCart(member));

    [Fact]
    public Task An_own_type_named_Exception_is_not_every_error() => Verify(
        """
        namespace Contoso
        {
            public class Exception : System.Exception { }

            public class Cart
            {
                public void Load() { try { } catch (Exception) { } }
            }
        }
        """);

    [Fact]
    public async Task The_message_says_what_to_do() => Assert.Equal(
        "Every error ends here without a trace, a bug as well as the one you expect. Fix: catch only the exception you expect, or log it, or rethrow. If any error may be dropped here, say why in a comment in the block.",
        await RuleTest<SwallowedErrorAnalyzer>.MessageAsync(InLoad("catch { }")));

    private static string InLoad(string caught) => InCart($"string? Load(string id) {{ string? found = id; try {{ found = Load(); }} {caught} return found; }}");

    private static string InCart(string member) =>
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Threading.Tasks;

        public class Cart
        {
            private readonly StringReader reader = new("");
            private bool failed;
            private int failures;

            string Load() => reader.ReadToEnd() + failed + failures;
            string Backup() => "";
            void Delete(int id) => failures = id;
            Task SaveAsync(Action then) { then(); return Task.CompletedTask; }
            {{member}}

            private class NotFound { }
            private static class Text { public static string Empty(string why) => why; }
        }
        """;

    private static Task Verify(string source) => RuleTest<SwallowedErrorAnalyzer>.VerifyAsync(source);
}
