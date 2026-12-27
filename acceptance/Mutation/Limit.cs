public static class Limit
{
    public static bool Allows(int count) => count > 0;
    public static bool Unrelated(int count) => count < 10;
}
