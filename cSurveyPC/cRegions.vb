Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Runtime.CompilerServices
Imports ClipperLib
Imports System.Collections.Generic

Namespace cSurvey.Drawings.Regions

    Public Class cGDIRegion
        Implements IDisposable
        Implements cIRegion

        Private oBaseRegion As Region

        Public Sub New(Path As GraphicsPath)
            oBaseRegion = New Region(Path)
        End Sub

        Public Function Contains(Graphics As Graphics, Path As GraphicsPath) As Boolean Implements cIRegion.Contains
            Using oRegion As Region = oBaseRegion.Clone()
                Call oRegion.Complement(Path)
                Return oRegion.IsEmpty(Graphics)
            End Using
        End Function

#Region "IDisposable Support"
        Private disposedValue As Boolean ' Per rilevare chiamate ridondanti

        ' IDisposable
        Protected Overridable Sub Dispose(disposing As Boolean)
            If Not Me.disposedValue Then
                If disposing Then
                    Call oBaseRegion.Dispose()
                End If
            End If
            Me.disposedValue = True
        End Sub

        ' Questo codice è aggiunto da Visual Basic per implementare in modo corretto il modello Disposable.
        Public Sub Dispose() Implements IDisposable.Dispose
            ' Non modificare questo codice. Inserire il codice di pulizia in Dispose(disposing As Boolean).
            Dispose(True)
            GC.SuppressFinalize(Me)
        End Sub
#End Region

    End Class

    'Compatibility adapter for existing designer callers. All area operations live in cPolygonRegion.
    Public Class cClipperRegion
        Implements cIRegion

        Private oGeometry As cPolygonRegion
        Private ReadOnly oCandidatePaths As New List(Of List(Of IntPoint))
        Private ReadOnly sScale As Single
        Private ReadOnly sAccurancy As Single
        Private disposedValue As Boolean

        Public Sub New(Path As GraphicsPath, Optional Scale As Single = 1000.0F, Optional Accurancy As Single = 0.1F)
            cGdiPolygonAdapter.Validate(Scale, Accurancy)
            sScale = Scale
            sAccurancy = Accurancy
            oGeometry = New cPolygonRegion(cGdiPolygonAdapter.ToPolygons(Path, Scale, Accurancy), cGdiPolygonAdapter.FillRule(Path))
        End Sub

        Public ReadOnly Property Scale As Single
            Get
                Return sScale
            End Get
        End Property

        Public ReadOnly Property Accurancy As Single
            Get
                Return sAccurancy
            End Get
        End Property

        'Return a copy: callers cannot mutate the region without updating its bounds.
        Public ReadOnly Property IntPaths As List(Of List(Of IntPoint))
            Get
                CheckDisposed()
                Return oGeometry.GetPaths()
            End Get
        End Property

        Public Function GetPath() As GraphicsPath
            CheckDisposed()
            Return cGdiPolygonAdapter.ToPath(oGeometry.GetPaths(), sScale)
        End Function

        Public Function Contains(Graphics As Graphics, Path As GraphicsPath) As Boolean Implements cIRegion.Contains
            CheckDisposed()
            Return oGeometry.Contains(cGdiPolygonAdapter.ToPolygons(Path, sScale, sAccurancy, oCandidatePaths), cGdiPolygonAdapter.FillRule(Path))
        End Function

        Public Function Union(Graphics As Graphics, Path As GraphicsPath) As Boolean
            CheckDisposed()
            oGeometry.UnionWith(cGdiPolygonAdapter.ToPolygons(Path, sScale, sAccurancy), cGdiPolygonAdapter.FillRule(Path))
            Return True
        End Function

        'Preserve the legacy meaning: this is an overlap query, NOT a mutating intersection.
        Public Function Intersect(Graphics As Graphics, Path As GraphicsPath) As Boolean
            CheckDisposed()
            Return oGeometry.Intersects(cGdiPolygonAdapter.ToPolygons(Path, sScale, sAccurancy), cGdiPolygonAdapter.FillRule(Path))
        End Function

        Public Shared Function IsCompletelyInside(subject As List(Of List(Of IntPoint)), container As List(Of List(Of IntPoint))) As Boolean
            Return New cPolygonRegion(container).Contains(subject)
        End Function

        'Keep the public legacy convention: 0=boundary, 1=inside, -1=outside.
        Public Shared Function PointInPolygon(pt As IntPoint, poly As List(Of IntPoint)) As Integer
            If poly Is Nothing Then Throw New ArgumentNullException(NameOf(poly))
            Dim inside As Boolean = False
            If poly.Count < 3 Then Return -1
            Dim previous = poly(poly.Count - 1)
            For Each current As IntPoint In poly
                Dim dx As New System.Numerics.BigInteger(current.X)
                dx -= previous.X
                Dim dy As New System.Numerics.BigInteger(current.Y)
                dy -= previous.Y
                Dim px As New System.Numerics.BigInteger(pt.X)
                px -= previous.X
                Dim py As New System.Numerics.BigInteger(pt.Y)
                py -= previous.Y
                Dim cross = dx * py - dy * px
                If cross.IsZero AndAlso pt.X >= Math.Min(previous.X, current.X) AndAlso pt.X <= Math.Max(previous.X, current.X) AndAlso pt.Y >= Math.Min(previous.Y, current.Y) AndAlso pt.Y <= Math.Max(previous.Y, current.Y) Then Return 0
                If (previous.Y > pt.Y) <> (current.Y > pt.Y) Then
                    If (dy.Sign > 0 AndAlso cross.Sign > 0) OrElse (dy.Sign < 0 AndAlso cross.Sign < 0) Then inside = Not inside
                End If
                previous = current
            Next
            Return If(inside, 1, -1)
        End Function

        Private Sub CheckDisposed()
            If disposedValue Then Throw New ObjectDisposedException(NameOf(cClipperRegion))
        End Sub

        Protected Overridable Sub Dispose(disposing As Boolean)
            If Not disposedValue Then
                oGeometry = Nothing
                disposedValue = True
            End If
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            Dispose(True)
            GC.SuppressFinalize(Me)
        End Sub
    End Class

End Namespace
