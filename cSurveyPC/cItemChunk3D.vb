Imports System.IO
Imports System.Windows.Forms.VisualStyles.VisualStyleElement.ProgressBar
Imports System.Windows.Forms.VisualStyles.VisualStyleElement.TreeView
Imports System.Windows.Media
Imports System.Windows.Media.Imaging
Imports System.Windows.Media.Media3D
Imports System.Xml
Imports cSurveyPC.cSurvey.Design3D
Imports DevExpress.XtraEditors.TextEditController
Imports HelixToolkit.Wpf

Namespace cSurvey.Design.Items
    Public Class cItemChunk3D
        Inherits cItem

        Private sID As String

        Private oModelFiles As cModelFiles3D

        Private oStations As cModelStations3D

        'Private oModel As Model3DGroup
        Private oModelTransform As cTransform3D

        Private oSourceModel As Model3DGroup
        Private oCachedModel As Model3DGroup

        Private iModelCutMode As cIModelOptions3D.CutModeEnum

        Public Function IsValid() As Boolean
            Return oStations.IsValid
        End Function

        Public Overrides ReadOnly Property HaveAffinity As Boolean
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property ModelTransform() As cTransform3D
            Get
                Return oModelTransform
            End Get
        End Property

        Public ReadOnly Property ModelFiles As cModelFiles3D
            Get
                Return oModelFiles
            End Get
        End Property

        Public ReadOnly Property Stations As cModelStations3D
            Get
                Return oStations
            End Get
        End Property

        Private Sub pChangeMaterial(Brush As ImageBrush)
            If TypeOf Brush.ImageSource Is BitmapImage Then
                Dim oImage As BitmapImage = Brush.ImageSource
                Dim oUri = oImage.UriSource
                If oUri IsNot Nothing Then
                    Dim oNewImage As New BitmapImage()
                    Dim filename = If(oUri.IsAbsoluteUri AndAlso oUri.IsFile, oUri.LocalPath, oUri.ToString())
                    Using stream As FileStream = File.OpenRead(filename)
                        oNewImage.BeginInit()
                        oNewImage.CacheOption = BitmapCacheOption.OnLoad
                        oNewImage.StreamSource = stream
                        oNewImage.EndInit()
                    End Using
                    If oNewImage.CanFreeze Then oNewImage.Freeze()
                    Brush.ImageSource = oNewImage
                End If
            End If
        End Sub

        Private Sub pProcessMaterial(Material As Material)
            If TypeOf Material Is DiffuseMaterial Then
                Dim oBrush As Brush = DirectCast(Material, DiffuseMaterial).Brush
                If TypeOf oBrush Is ImageBrush Then
                    Call pChangeMaterial(DirectCast(oBrush, ImageBrush))
                End If
            ElseIf TypeOf Material Is SpecularMaterial Then
                Dim oBrush As Brush = DirectCast(Material, SpecularMaterial).Brush
                If TypeOf oBrush Is ImageBrush Then
                    Call pChangeMaterial(DirectCast(oBrush, ImageBrush))
                End If
            ElseIf TypeOf Material Is MaterialGroup Then
                For Each oMaterial In DirectCast(Material, MaterialGroup).Children
                    Call pProcessMaterial(oMaterial)
                Next
            End If
        End Sub

        Private oOriginalMaterialCache As Dictionary(Of GeometryModel3D, Material()) = New Dictionary(Of GeometryModel3D, Material())

        Private Sub pResetModelCache()
            oCachedModel = Nothing
            If oOriginalMaterialCache IsNot Nothing Then Call oOriginalMaterialCache.Clear()
        End Sub

        ''' <summary>
        ''' Get model with provided paintoptions
        ''' </summary>
        ''' <param name="Options">Paintoptions with colors and other settings</param>
        ''' <returns></returns>
        Friend ReadOnly Property GetModel(Options As cOptions3D) As Model3DGroup
            Get
                If Options.ChunkCutMode <> iModelCutMode Then
                    Call pResetModelCache()
                    iModelCutMode = Options.ChunkCutMode
                End If
                If oCachedModel Is Nothing Then
                    'CuttingPlaneGroup replaces geometry on its models. Keep the source out of the visual tree.
                    If oSourceModel Is Nothing Then
                        oSourceModel = LoadModel()
                        For Each part As GeometryModel3D In oSourceModel.Children
                            If part.Geometry IsNot Nothing AndAlso part.Geometry.CanFreeze Then part.Geometry.Freeze()
                        Next
                    End If
                    oCachedModel = New Model3DGroup With {.Transform = oSourceModel.Transform}
                    For Each part As GeometryModel3D In oSourceModel.Children
                        oCachedModel.Children.Add(New GeometryModel3D With {
                            .Geometry = part.Geometry, .Transform = part.Transform,
                            .Material = part.Material, .BackMaterial = part.BackMaterial})
                    Next
                    Call oOriginalMaterialCache.Clear()
                    For Each oSubModel As GeometryModel3D In oCachedModel.Children
                        oOriginalMaterialCache.Add(oSubModel, {oSubModel.Material, oSubModel.BackMaterial})
                    Next
                End If

                If Options.DrawChunkColoringMode = cOptions3D.ChunkColoringMode.CavesAndBranches Then
                    Dim oColor = MyBase.Survey.Properties.CaveInfos.GetColor(MyBase.Cave, MyBase.Branch, System.Drawing.Color.LightGray)
                    If Options.ChunkColorGray Then oColor = modPaint.GrayColor(oColor)
                    Dim sharedMaterial = MaterialHelper.CreateMaterial(oColor.ToMediaColor)
                    For Each oSubModel As GeometryModel3D In oCachedModel.Children
                        oSubModel.Material = sharedMaterial
                        oSubModel.BackMaterial = oSubModel.Material
                    Next
                Else
                    For Each oSubModel As GeometryModel3D In oCachedModel.Children
                        Dim oMaterials As Material() = oOriginalMaterialCache(oSubModel)
                        oSubModel.Material = oMaterials(0)
                        oSubModel.BackMaterial = oMaterials(1)
                    Next
                End If

                Return oCachedModel
            End Get
        End Property

        ''' <summary>
        ''' Load and return a new instance of the 3D model
        ''' </summary>
        ''' <returns></returns>
        Public Function LoadModel() As Model3DGroup
            Dim sTempPath As String = oModelFiles.WriteAll(IO.Path.GetTempPath)
            Try
                Dim importer As New ModelImporter()
                Dim loaded = importer.Load(IO.Path.Combine(sTempPath, oModelFiles.MainFile))
                For Each part As GeometryModel3D In loaded.Children
                    pProcessMaterial(part.Material)
                    pProcessMaterial(part.BackMaterial)
                Next
                Return loaded
            Finally
                My.Computer.FileSystem.DeleteDirectory(sTempPath, FileIO.DeleteDirectoryOption.DeleteAllContents)
            End Try
        End Function

        ''' <summary>
        ''' SPERIMENTAL FUNCTION...
        ''' </summary>
        ''' <returns></returns>
        Public Function GetPlanImage() As cItemChunk3DImage
            Using frmICPR As frmItemChunk3DPlanRenderer = New frmItemChunk3DPlanRenderer(Me, 1024, 768)
                frmICPR.ShowDialog()
                frmICPR.Close()
            End Using
        End Function

        Public ReadOnly Property ID As String
            Get
                Return sID
            End Get
        End Property

        Friend Sub New(ByVal Survey As cSurvey, ByVal Design As cDesign3D, ByVal Layer As cLayer3D, ByVal File As cFile, ByVal Item As XmlElement)
            Call MyBase.New(Survey, Design, Layer, File, Item)
            sID = Item.GetAttribute("id")

            oModelFiles = New cModelFiles3D(Me, File, Item.Item("files"))

            oStations = New cModelStations3D(MyBase.Survey, Item.Item("stations"))
            oModelTransform = New cTransform3D(MyBase.Survey, Item.Item("t"))
        End Sub

        Public Sub New(Survey As cSurvey, Design As cDesign3D, ByVal Layer As cLayer3D, Category As cIItem.cItemCategoryEnum, Filename As String)
            Call MyBase.New(Survey, Design, Design.Layers(cLayers.LayerTypeEnum.Base), cIItem.cItemTypeEnum.Chunk3D, Category)

            sID = Guid.NewGuid.ToString

            oModelFiles = New cModelFiles3D(Me, Filename)

            oStations = New cModelStations3D(MyBase.Survey)
            oModelTransform = New cTransform3D(MyBase.Survey)
        End Sub

        Friend Overrides Function SaveTo(ByVal File As cFile, ByVal Document As XmlDocument, ByVal Parent As XmlElement, Options As cSurvey.SaveOptionsEnum) As XmlElement
            Dim oXmlItem As XmlElement = MyBase.SaveTo(File, Document, Parent, Options)

            oXmlItem.SetAttribute("id", sID)

            Call oModelFiles.SaveTo(File, Document, oXmlItem, Options)
            Call oStations.SaveTo(File, Document, oXmlItem)
            Call oModelTransform.SaveTo(File, Document, oXmlItem)

            Call Parent.AppendChild(oXmlItem)
            Return oXmlItem
        End Function

        Public Overrides ReadOnly Property CanBeCopied As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides Property DesignAffinity As DesignAffinityEnum
            Get
                Return DesignAffinityEnum.Design
            End Get
            Set(ByVal value As DesignAffinityEnum)
                'readonly....
            End Set
        End Property

        Public Overrides Property HiddenInPreview As Boolean
            Get
                Return False
            End Get
            Set(ByVal value As Boolean)

            End Set
        End Property

        Public Overrides ReadOnly Property CanBeHiddenInDesign As Boolean
            Get
                Return True
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeHiddenInPreview As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeLocked As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeSendedToOtherDesign As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeDeleted As Boolean
            Get
                Return True
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeReduced As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides Sub SetCave(ByVal Cave As cCaveInfo, Optional ByVal Branch As cCaveInfoBranch = Nothing, Optional ByVal BindSegment As Boolean = True)
            If Cave Is Nothing Then
                Call SetCave("", "", BindSegment)
            Else
                Call SetCave(Cave.Name, If(Branch Is Nothing, "", Branch.Path), BindSegment)
            End If
        End Sub

        Public Overrides ReadOnly Property HaveTransparency As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property BindMode As cItem.BindModeEnum
            Get
                Return BindModeEnum.None
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeBinded As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeClipped As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeCombined As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeConverted As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeDivided As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeMoved As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeResized As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeRotated As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanBeWarped As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property CanImportGeneric As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides Function FromGeneric(Item As cItemGeneric, Optional Clear As Boolean = False) As Boolean

        End Function

        Public Overrides ReadOnly Property HaveBrush As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveEditablePoints As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveFont As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveImage As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveLineType As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HavePen As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveCrossSection As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveSplayBorder As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveQuota As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveSign As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveSketch As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property HaveText As Boolean
            Get
                Return False
            End Get
        End Property

        Public Overrides ReadOnly Property MaxPointsCount As Integer
            Get
                Return 0
            End Get
        End Property

        Friend Overrides Sub Paint(Graphics As System.Drawing.Graphics, PaintOptions As cOptionsCenterline, Options As cItem.PaintOptionsEnum, Selected As SelectionModeEnum)

        End Sub

        Friend Overrides Sub Render(Graphics As System.Drawing.Graphics, PaintOptions As cOptionsCenterline, Options As cItem.PaintOptionsEnum, ByVal Selected As SelectionModeEnum)

        End Sub

        Friend Overrides Function ToSvg(PaintOptions As cOptionsCenterline, Options As cSVGWriter.SVGOptionsEnum) As cSVGWriter
            Return Nothing
        End Function

        Friend Overrides Function ToSvgItem(SVG As cSVGWriter, PaintOptions As cOptionsCenterline) As System.Xml.XmlElement
            Return Nothing
        End Function

    End Class

    Public Class cItemChunk3DImage
        Private oImage As Image

        Private oPoint1 As Point
        Private oPoint2 As Point

        Friend Sub New(Image As Image, Point1 As Point, Point2 As Point)
            oImage = Image
            oPoint1 = Point1
            oPoint2 = Point2
        End Sub

        Public ReadOnly Property Point1 As Point
            Get
                Return oPoint1
            End Get
        End Property

        Public ReadOnly Property Point2 As Point
            Get
                Return oPoint2
            End Get
        End Property

        Public ReadOnly Property Image As Image
            Get
                Return oImage
            End Get
        End Property
    End Class
End Namespace
