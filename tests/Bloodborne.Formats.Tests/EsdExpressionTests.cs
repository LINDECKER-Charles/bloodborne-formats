namespace Bloodborne.Formats.Tests;

/// <summary>The expected bytes are evaluators of the lamp script t241000 (m24_01), copied as the game stores them.</summary>
public class EsdExpressionTests
{
    private static readonly EsdExpression Zero = EsdExpression.Constant(0);

    [Fact]
    public void A_disjunction_of_flag_tests_on_machine_arguments_is_the_games()
    {
        var expression = EsdExpression.AnyOf(
            EsdExpression.Call(15, EsdExpression.Argument(0)).Is(EsdComparison.Equal, 0),
            EsdExpression.Call(15, EsdExpression.Argument(1)).Is(EsdComparison.Equal, 1));

        Assert.Equal("4F40B885A640954F41B885A6419599A1", Hex(expression));
    }

    [Fact]
    public void A_distance_test_or_a_function_test_is_the_games() =>
        Assert.Equal("4184A643946184A6419599A1", Hex(EsdExpression.AnyOf(
            EsdExpression.Call(1).Is(EsdComparison.Greater, 3),
            EsdExpression.Call(33).Is(EsdComparison.Equal, 1))));

    [Fact]
    public void A_conjunction_is_the_lamps_talk_check()
    {
        var expression = EsdExpression.All(
            EsdExpression.Call(14).Is(EsdComparison.Equal, 0),
            EsdExpression.Call(31).Is(EsdComparison.Equal, 0),
            EsdExpression.Call(19).Is(EsdComparison.Equal, 0),
            EsdExpression.Call(27).Is(EsdComparison.Equal, 0),
            EsdExpression.Call(26).Is(EsdComparison.Equal, 0));

        // The game's evaluator goes on with "&& (1 == B7 f56(arg0))", a form this builder does not write.
        Assert.StartsWith(Hex(expression)[..^2], "4E84A64095A65F84A6409598A65384A6409598A65B84A6409598A65A84A64095984195B77840B885A698A1",
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_call_finished_test_is_the_parent_condition_of_the_games_calls() =>
        Assert.Equal("B9BA96A1", Hex(EsdExpression.CallFinished));

    [Fact]
    public void A_flag_computed_from_machine_arguments_is_the_lamps()
    {
        var flag = EsdExpression.Sum(10007810, EsdExpression.ArgumentTimes(1, 10000), EsdExpression.ArgumentTimes(2, 20));

        Assert.Equal("4F8202B5980041B882102700008F8C42B8548F8C85A64095A1",
            Hex(EsdExpression.Call(15, flag).Is(EsdComparison.Equal, 0)));
    }

    [Fact]
    public void A_sum_of_a_call_is_refused() =>
        Assert.Throws<ArgumentException>(() => EsdExpression.Sum(1, EsdExpression.Call(15, Zero)));

    [Fact]
    public void A_call_inside_a_call_argument_is_refused() =>
        Assert.Throws<ArgumentException>(() => EsdExpression.Call(47, EsdExpression.Call(15, Zero)));

    [Fact]
    public void Single_terms_are_left_as_they_are() =>
        Assert.Equal(Hex(EsdExpression.Call(15, Zero)), Hex(EsdExpression.All(EsdExpression.Call(15, Zero))));

    [Fact]
    public void The_machine_arguments_read_are_found_past_constants_of_any_size()
    {
        var expression = EsdExpression.Call(47, EsdExpression.Constant(3), EsdExpression.Argument(0), EsdExpression.Constant(2),
            EsdExpression.Sum(184, EsdExpression.ArgumentTimes(1, 1), EsdExpression.ArgumentTimes(4, 1)), EsdExpression.Constant(1));

        Assert.Equal([0, 1, 4], EsdBytecode.ArgumentsRead(expression.ToBytecode()).Order());
        Assert.Empty(EsdBytecode.ArgumentsRead(EsdBytecode.CallEquals(15, [72100960], 1)));
    }

    private static string Hex(EsdExpression expression) => Convert.ToHexString(expression.ToBytecode().Span);
}
