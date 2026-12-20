namespace GRANDEX.Models;

/// <summary>Bungkus semua jawaban backend.</summary>
public record Amplop<T>(T Data, Paging? Paging);

public record Paging(int Page, int Size, long TotalItem, long TotalPage);
