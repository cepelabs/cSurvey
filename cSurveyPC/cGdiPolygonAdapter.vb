Imports System
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports ClipperLib

Namespace cSurvey.Drawings.Regions
    'The only conversion boundary between GDI+ curves and the integer polygon core.
    Friend NotInheritable Class cGdiPolygonAdapter
        Private Sub New()
        End Sub

        Public Shared Sub Validate(scale As Single, accuracy As Single)
            If Single.IsNaN(scale) OrElse Single.IsInfinity(scale) OrElse scale <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(scale))
            If Single.IsNaN(accuracy) OrElse Single.IsInfinity(accuracy) OrElse accuracy <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(accuracy))
        End Sub

        Public Shared Function FillRule(path As GraphicsPath) As PolyFillType
            If path Is Nothing Then Throw New ArgumentNullException(NameOf(path))
            Return If(path.FillMode = FillMode.Alternate, PolyFillType.pftEvenOdd, PolyFillType.pftNonZero)
        End Function

        Public Shared Function ToPolygons(path As GraphicsPath, scale As Single, accuracy As Single, Optional destination As List(Of List(Of IntPoint)) = Nothing) As List(Of List(Of IntPoint))
            If path Is Nothing Then Throw New ArgumentNullException(NameOf(path))
            Validate(scale, accuracy)
            Dim result = If(destination, New List(Of List(Of IntPoint)))
            If path.PointCount = 0 Then
                result.Clear()
                Return result
            End If
            Dim contourCount As Integer
            Using flattened As GraphicsPath = DirectCast(path.Clone(), GraphicsPath)
                'Accuracy is in document units, independent of zoom/DPI; integer quantization adds 0.5/scale per axis.
                flattened.Flatten(Nothing, accuracy)
                Dim points = flattened.PathPoints
                Dim types = flattened.PathTypes
                Dim current As List(Of IntPoint) = Nothing
                For index As Integer = 0 To points.Length - 1
                    If (types(index) And CByte(PathPointType.PathTypeMask)) = CByte(PathPointType.Start) OrElse current Is Nothing Then
                        If contourCount < result.Count Then
                            current = result(contourCount)
                            current.Clear()
                        Else
                            current = New List(Of IntPoint)
                            result.Add(current)
                        End If
                        contourCount += 1
                    End If
                    current.Add(New IntPoint(ToInteger(points(index).X, scale), ToInteger(points(index).Y, scale)))
                Next
            End Using
            If result.Count > contourCount Then result.RemoveRange(contourCount, result.Count - contourCount)
            Return result
        End Function

        Private Shared Function ToInteger(value As Single, scale As Single) As Long
            Dim scaled As Double = CDbl(value) * CDbl(scale)
            'Stay inside the exactly representable integer range of Double, well inside Clipper's range.
            If Double.IsNaN(scaled) OrElse Double.IsInfinity(scaled) OrElse Math.Abs(scaled) > 4503599627370495.0 Then Throw New ArgumentOutOfRangeException(NameOf(value))
            Return CLng(Math.Round(scaled, MidpointRounding.AwayFromZero))
        End Function

        Public Shared Function ToPath(paths As List(Of List(Of IntPoint)), scale As Single) As GraphicsPath
            Dim result As New GraphicsPath(FillMode.Winding)
            Try
                For Each contour In paths
                    If contour.Count < 3 Then Continue For
                    Dim points(contour.Count - 1) As PointF
                    For index As Integer = 0 To contour.Count - 1
                        points(index) = New PointF(CSng(CDbl(contour(index).X) / scale), CSng(CDbl(contour(index).Y) / scale))
                    Next
                    result.AddPolygon(points)
                Next
                Return result
            Catch
                result.Dispose()
                Throw
            End Try
        End Function
    End Class
End Namespace
