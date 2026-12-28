Imports System
Imports System.Collections.Generic
Imports System.Numerics
Imports ClipperLib

Namespace cSurvey.Drawings.Regions
    'Immutable BVH over the canonical filled area's edges. Query paths are never retained.
    'A rectangle with no boundary crossing lies entirely in one face: one exact point test
    'then classifies every possible filled candidate inside that rectangle, including holes.
    Friend NotInheritable Class cPreparedPolygonBoundary
        Private Structure Edge
            Friend A As IntPoint
            Friend B As IntPoint
            Friend Left As Long
            Friend Top As Long
            Friend Right As Long
            Friend Bottom As Long
        End Structure

        Private Class Node
            Friend Left As Long
            Friend Top As Long
            Friend Right As Long
            Friend Bottom As Long
            Friend First As Integer
            Friend Count As Integer
            Friend Low As Node
            Friend High As Node
        End Class

        Private ReadOnly edges As Edge()
        Private ReadOnly root As Node

        Friend Sub New(paths As List(Of List(Of IntPoint)))
            Dim count As Integer
            For Each path In paths
                count += path.Count
            Next
            If count = 0 Then
                edges = New Edge() {}
                Return
            End If
            ReDim edges(count - 1)
            Dim index As Integer
            For Each path In paths
                Dim previous = path(path.Count - 1)
                For Each point In path
                    edges(index) = New Edge With {.A = previous, .B = point, .Left = Math.Min(previous.X, point.X), .Top = Math.Min(previous.Y, point.Y), .Right = Math.Max(previous.X, point.X), .Bottom = Math.Max(previous.Y, point.Y)}
                    previous = point
                    index += 1
                Next
            Next
            root = Build(0, edges.Length)
        End Sub

        'True means the result is certain. False delegates to the exact polygon overlay.
        Friend Function TryContainsBox(box As cPolygonBounds, ByRef inside As Boolean) As Boolean
            If root Is Nothing Then
                inside = False
                Return True
            End If
            If Touches(root, box) Then Return False
            inside = RayParity(root, box.Left, box.Top)
            Return True
        End Function

        Private Function Build(first As Integer, count As Integer) As Node
            Dim item As New Node With {.First = first, .Count = count, .Left = Long.MaxValue, .Top = Long.MaxValue, .Right = Long.MinValue, .Bottom = Long.MinValue}
            For index As Integer = first To first + count - 1
                Dim edge = edges(index)
                item.Left = Math.Min(item.Left, edge.Left)
                item.Top = Math.Min(item.Top, edge.Top)
                item.Right = Math.Max(item.Right, edge.Right)
                item.Bottom = Math.Max(item.Bottom, edge.Bottom)
            Next
            If count <= 8 Then Return item
            Dim byX = (CDbl(item.Right) - item.Left) >= (CDbl(item.Bottom) - item.Top)
            Array.Sort(edges, first, count, Comparer(Of Edge).Create(
                Function(a, b) If(byX, (CDbl(a.Left) + a.Right).CompareTo(CDbl(b.Left) + b.Right), (CDbl(a.Top) + a.Bottom).CompareTo(CDbl(b.Top) + b.Bottom))))
            Dim half = count \ 2
            item.Low = Build(first, half)
            item.High = Build(first + half, count - half)
            Return item
        End Function

        Private Function Touches(item As Node, box As cPolygonBounds) As Boolean
            If item.Right < box.Left OrElse item.Left > box.Right OrElse item.Bottom < box.Top OrElse item.Top > box.Bottom Then Return False
            If item.Low IsNot Nothing Then Return Touches(item.Low, box) OrElse Touches(item.High, box)
            For index As Integer = item.First To item.First + item.Count - 1
                Dim edge = edges(index)
                If edge.Right < box.Left OrElse edge.Left > box.Right OrElse edge.Bottom < box.Top OrElse edge.Top > box.Bottom Then Continue For
                'After AABB overlap, a segment misses the rectangle iff all four corners
                'are strictly on the same side of its supporting line (convex SAT).
                Dim sign = Orientation(edge.A, edge.B, box.Left, box.Top)
                If sign = 0 OrElse Orientation(edge.A, edge.B, box.Right, box.Top) <> sign OrElse
                    Orientation(edge.A, edge.B, box.Right, box.Bottom) <> sign OrElse Orientation(edge.A, edge.B, box.Left, box.Bottom) <> sign Then Return True
            Next
            Return False
        End Function

        Private Function RayParity(item As Node, x As Long, y As Long) As Boolean
            If y < item.Top OrElse y >= item.Bottom OrElse item.Right < x Then Return False
            If item.Low IsNot Nothing Then Return RayParity(item.Low, x, y) Xor RayParity(item.High, x, y)
            Dim parity As Boolean
            For index As Integer = item.First To item.First + item.Count - 1
                Dim edge = edges(index)
                If (edge.A.Y > y) = (edge.B.Y > y) OrElse edge.Right < x Then Continue For
                Dim sign = Orientation(edge.A, edge.B, x, y)
                If (edge.B.Y > edge.A.Y AndAlso sign > 0) OrElse (edge.B.Y < edge.A.Y AndAlso sign < 0) Then parity = Not parity
            Next
            Return parity
        End Function

        Private Shared Function Orientation(a As IntPoint, b As IntPoint, x As Long, y As Long) As Integer
            'Decimal arithmetic is exact here and does not allocate. At extreme coordinates
            'switch to BigInteger rather than risk overflow or floating-point topology errors.
            Const limit As Long = 10000000000000L
            If a.X >= -limit AndAlso a.X <= limit AndAlso a.Y >= -limit AndAlso a.Y <= limit AndAlso
                b.X >= -limit AndAlso b.X <= limit AndAlso b.Y >= -limit AndAlso b.Y <= limit AndAlso x >= -limit AndAlso x <= limit AndAlso y >= -limit AndAlso y <= limit Then
                Dim cross = (CDec(b.X) - a.X) * (CDec(y) - a.Y) - (CDec(b.Y) - a.Y) * (CDec(x) - a.X)
                Return Math.Sign(cross)
            End If
            Dim dx = New BigInteger(b.X) - New BigInteger(a.X)
            Dim dy = New BigInteger(b.Y) - New BigInteger(a.Y)
            Dim px = New BigInteger(x) - New BigInteger(a.X)
            Dim py = New BigInteger(y) - New BigInteger(a.Y)
            Return (dx * py - dy * px).Sign
        End Function
    End Class
End Namespace
