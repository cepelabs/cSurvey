Imports System
Imports System.Collections.Generic
Imports ClipperLib

Namespace cSurvey.Drawings.Regions
    'Coordinates are integer grid units, supplied by the caller (no screen or DPI dependency).
    Public Structure cPolygonBounds
        Public ReadOnly IsEmpty As Boolean
        Public ReadOnly Left As Long
        Public ReadOnly Top As Long
        Public ReadOnly Right As Long
        Public ReadOnly Bottom As Long

        Friend Sub New(empty As Boolean, leftValue As Long, topValue As Long, rightValue As Long, bottomValue As Long)
            IsEmpty = empty
            Left = leftValue
            Top = topValue
            Right = rightValue
            Bottom = bottomValue
        End Sub

        Public Function Contains(other As cPolygonBounds) As Boolean
            Return other.IsEmpty OrElse (Not IsEmpty AndAlso other.Left >= Left AndAlso other.Right <= Right AndAlso other.Top >= Top AndAlso other.Bottom <= Bottom)
        End Function

        Public Function Intersects(other As cPolygonBounds) As Boolean
            Return Not IsEmpty AndAlso Not other.IsEmpty AndAlso Left <= other.Right AndAlso Right >= other.Left AndAlso Top <= other.Bottom AndAlso Bottom >= other.Top
        End Function
    End Structure

    'Closed, filled polygon areas. Boundaries are included; an empty area is contained in every area.
    'Instances are mutable and must not be mutated concurrently. Input/output paths are copied.
    Public Class cPolygonRegion
        Private oPaths As List(Of List(Of IntPoint))
        Private oBounds As cPolygonBounds
        Private oBoundary As cPreparedPolygonBoundary
        Private Const MaxCoordinate As Long = 4611686018427387903L

        Public Sub New(paths As List(Of List(Of IntPoint)), Optional fillRule As PolyFillType = PolyFillType.pftNonZero)
            SetPaths(Normalize(paths, fillRule))
        End Sub

        Public ReadOnly Property Bounds As cPolygonBounds
            Get
                Return oBounds
            End Get
        End Property

        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return oPaths.Count = 0
            End Get
        End Property

        Public Function GetPaths() As List(Of List(Of IntPoint))
            Return CopyPaths(oPaths)
        End Function

        Public Function Contains(paths As List(Of List(Of IntPoint)), Optional fillRule As PolyFillType = PolyFillType.pftNonZero) As Boolean
            Dim rawBounds = ValidateAndGetBounds(paths)
            If rawBounds.IsEmpty Then Return True
            Dim inside As Boolean
            If oBoundary.TryContainsBox(rawBounds, inside) Then
                'No boundary crosses the candidate's entire bounding rectangle.
                'If inside, every possible filled face is contained (even self-intersections).
                If inside Then Return True
                'An outside path can still fill to an empty area (collinear/canceling rings).
                Return Normalize(paths, fillRule).Count = 0
            End If
            'Only candidates near the actual boundary require an expensive polygon overlay.
            Dim candidate = Normalize(paths, fillRule)
            If candidate.Count = 0 Then Return True
            If Not oBounds.Contains(GetBounds(candidate)) Then Return False
            Return Execute(candidate, oPaths, ClipType.ctDifference).Count = 0
        End Function

        'Positive-area overlap; touching at an edge or vertex alone is not an intersection.
        Public Function Intersects(paths As List(Of List(Of IntPoint)), Optional fillRule As PolyFillType = PolyFillType.pftNonZero) As Boolean
            Dim candidate = Normalize(paths, fillRule)
            If Not oBounds.Intersects(GetBounds(candidate)) Then Return False
            Return Execute(oPaths, candidate, ClipType.ctIntersection).Count <> 0
        End Function

        Public Sub UnionWith(paths As List(Of List(Of IntPoint)), Optional fillRule As PolyFillType = PolyFillType.pftNonZero)
            SetPaths(Execute(oPaths, Normalize(paths, fillRule), ClipType.ctUnion))
        End Sub

        Public Sub IntersectWith(paths As List(Of List(Of IntPoint)), Optional fillRule As PolyFillType = PolyFillType.pftNonZero)
            SetPaths(Execute(oPaths, Normalize(paths, fillRule), ClipType.ctIntersection))
        End Sub

        Public Sub DifferenceWith(paths As List(Of List(Of IntPoint)), Optional fillRule As PolyFillType = PolyFillType.pftNonZero)
            SetPaths(Execute(oPaths, Normalize(paths, fillRule), ClipType.ctDifference))
        End Sub

        Private Sub SetPaths(paths As List(Of List(Of IntPoint)))
            Dim prepared As New cPreparedPolygonBoundary(paths)
            oPaths = paths
            oBounds = GetBounds(paths)
            oBoundary = prepared
        End Sub

        Private Shared Function ValidateAndGetBounds(paths As List(Of List(Of IntPoint))) As cPolygonBounds
            If paths Is Nothing Then Throw New ArgumentNullException(NameOf(paths))
            Dim found As Boolean
            Dim leftValue As Long = Long.MaxValue, topValue As Long = Long.MaxValue
            Dim rightValue As Long = Long.MinValue, bottomValue As Long = Long.MinValue
            For Each path In paths
                If path Is Nothing Then Throw New ArgumentException("A polygon cannot be Nothing.", NameOf(paths))
                For Each point In path
                    If point.X < -MaxCoordinate OrElse point.X > MaxCoordinate OrElse point.Y < -MaxCoordinate OrElse point.Y > MaxCoordinate Then Throw New ArgumentOutOfRangeException(NameOf(paths))
                    If path.Count < 3 Then Continue For
                    found = True
                    leftValue = Math.Min(leftValue, point.X)
                    topValue = Math.Min(topValue, point.Y)
                    rightValue = Math.Max(rightValue, point.X)
                    bottomValue = Math.Max(bottomValue, point.Y)
                Next
            Next
            Return New cPolygonBounds(Not found, If(found, leftValue, 0), If(found, topValue, 0), If(found, rightValue, 0), If(found, bottomValue, 0))
        End Function

        Private Shared Function CopyPaths(paths As List(Of List(Of IntPoint))) As List(Of List(Of IntPoint))
            If paths Is Nothing Then Throw New ArgumentNullException(NameOf(paths))
            Dim result As New List(Of List(Of IntPoint))(paths.Count)
            For Each path In paths
                If path Is Nothing Then Throw New ArgumentException("A polygon cannot be Nothing.", NameOf(paths))
                For Each point In path
                    If point.X < -MaxCoordinate OrElse point.X > MaxCoordinate OrElse point.Y < -MaxCoordinate OrElse point.Y > MaxCoordinate Then
                        Throw New ArgumentOutOfRangeException(NameOf(paths), "Coordinate exceeds the Clipper integer range.")
                    End If
                Next
                'A filled area implicitly closes its contours, as Region(GraphicsPath) does.
                If path.Count >= 3 Then result.Add(New List(Of IntPoint)(path))
            Next
            Return result
        End Function

        Private Shared Function Normalize(paths As List(Of List(Of IntPoint)), fillRule As PolyFillType) As List(Of List(Of IntPoint))
            Dim input = CopyPaths(paths)
            Dim result As New List(Of List(Of IntPoint))
            If input.Count = 0 Then Return result
            Dim engine As New Clipper
            If Not engine.AddPolygons(input, PolyType.ptSubject) Then Return result
            If Not engine.Execute(ClipType.ctUnion, result, fillRule, fillRule) Then Throw New InvalidOperationException("Polygon normalization failed.")
            Return result
        End Function

        Private Shared Function Execute(subject As List(Of List(Of IntPoint)), clip As List(Of List(Of IntPoint)), operation As ClipType) As List(Of List(Of IntPoint))
            If subject.Count = 0 Then
                If operation = ClipType.ctUnion Then Return CopyPaths(clip)
                Return New List(Of List(Of IntPoint))
            End If
            If clip.Count = 0 Then
                If operation = ClipType.ctIntersection Then Return New List(Of List(Of IntPoint))
                Return CopyPaths(subject)
            End If
            Dim engine As New Clipper
            engine.AddPolygons(subject, PolyType.ptSubject)
            engine.AddPolygons(clip, PolyType.ptClip)
            Dim result As New List(Of List(Of IntPoint))
            If Not engine.Execute(operation, result, PolyFillType.pftNonZero, PolyFillType.pftNonZero) Then Throw New InvalidOperationException("Polygon operation failed.")
            Return result
        End Function

        Private Shared Function GetBounds(paths As List(Of List(Of IntPoint))) As cPolygonBounds
            If paths.Count = 0 Then Return New cPolygonBounds(True, 0, 0, 0, 0)
            Dim leftValue As Long = Long.MaxValue, topValue As Long = Long.MaxValue
            Dim rightValue As Long = Long.MinValue, bottomValue As Long = Long.MinValue
            For Each path In paths
                For Each point In path
                    leftValue = Math.Min(leftValue, point.X)
                    topValue = Math.Min(topValue, point.Y)
                    rightValue = Math.Max(rightValue, point.X)
                    bottomValue = Math.Max(bottomValue, point.Y)
                Next
            Next
            Return New cPolygonBounds(False, leftValue, topValue, rightValue, bottomValue)
        End Function
    End Class
End Namespace
