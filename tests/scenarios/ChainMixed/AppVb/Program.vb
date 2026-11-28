' The Visual Basic app of the mixed chain: 84 is 42 through the C# wrapper plus 42 through the F# one.
''' <summary>Prints what the chain computes, and exits with 0 when it is right.</summary>
Module Program
    ''' <summary>The program's entry point.</summary>
    ''' <returns>0 when the chain answered 84, else 1.</returns>
    Function Main() As Integer
        Dim sum As Integer = Chain.Level3.Level3Api.Sum(40, 2)
        System.Console.WriteLine("vb app: chain: " & sum)
        Return If(sum = 84, 0, 1)
    End Function
End Module
