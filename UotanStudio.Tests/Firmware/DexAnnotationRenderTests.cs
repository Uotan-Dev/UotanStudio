using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class DexAnnotationRenderTests
{
    [Fact]
    public void ClassFieldMethodAndParameterAnnotations_AreRendered()
    {
        var dex = BuildAnnotatedDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("@com.example.Marker(name = \"hi\")", output);
        Assert.Contains("@SuppressWarnings({ \"unchecked\" })", output);
        Assert.Contains("@com.example.NotNull", output);
        Assert.Contains("@Deprecated", output);
        Assert.Contains("@Override", output);
        Assert.Contains("@Throws({ java.io.IOException.class })", output);
        Assert.Contains("public static int field = 5;", output);
        Assert.Contains("public void call(@com.example.NotNull java.lang.String p1);", output);
    }

    [Fact]
    public void StaticValues_ArrayEnumFieldMethodAnnotationAndUnsupported_AreRendered()
    {
        var dex = BuildStaticValueDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("public static int[] arr = new int[] { 1, 2 };", output);
        Assert.Contains("public static com.example.EnumHolder enumValue = com.example.EnumHolder.A;", output);
        Assert.Contains("public static java.lang.String fieldValue = com.example.FieldHolder.CONST;", output);
        Assert.Contains("public static java.lang.Object methodValue = com.example.MethodHolder::target;", output);
        Assert.Contains("public static java.lang.Object annotationValue = @com.example.Marker(name = \"hi\");", output);
        Assert.Contains("public static java.lang.Object bad; // decompiler: static value unsupported", output);
    }

    private static DexFile BuildAnnotatedDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Annotated;",
            "Ljava/lang/Object;",
            "V",
            "run",
            "()V",
            "Lcom/example/Marker;",
            "name",
            "hi",
            "Lcom/example/NotNull;",
            "Ljava/lang/Deprecated;",
            "Ldalvik/annotation/Throws;",
            "Ljava/io/IOException;",
            "value",
            "field",
            "I",
            "call",
            "(Ljava/lang/String;)V",
            "Ljava/lang/String;",
            "Ljava/lang/SuppressWarnings;",
            "unchecked",
            "Ldalvik/annotation/Override;"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Annotated;",
            "Ljava/lang/Object;",
            "V",
            "Lcom/example/Marker;",
            "Lcom/example/NotNull;",
            "Ljava/lang/Deprecated;",
            "Ldalvik/annotation/Throws;",
            "Ljava/io/IOException;",
            "I",
            "Ljava/lang/String;",
            "Ljava/lang/SuppressWarnings;",
            "Ldalvik/annotation/Override;"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 2, ReturnTypeIndex = 2 });
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 2, ReturnTypeIndex = 2, ParameterTypeIndices = [9] });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 1, NameIndex = 15 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 8, NameIndex = 13 });

        var marker = new AnnotationItem { TypeIndex = 3 };
        marker.Elements.Add(new AnnotationElement { NameIndex = 6, Value = EncodedValue.String(7) });
        var suppress = new AnnotationItem { TypeIndex = 10 };
        suppress.Elements.Add(new AnnotationElement { NameIndex = 12, Value = EncodedValue.Array(EncodedValue.String(19)) });
        var classSet = new AnnotationSet();
        classSet.Annotations.Add(marker);
        classSet.Annotations.Add(suppress);

        var deprecated = new AnnotationItem { TypeIndex = 5 };
        var throwsItem = new AnnotationItem { TypeIndex = 6 };
        throwsItem.Elements.Add(new AnnotationElement { NameIndex = 12, Value = EncodedValue.Array(EncodedValue.TypeRef(7)) });
        var methodSet = new AnnotationSet();
        methodSet.Annotations.Add(deprecated);
        methodSet.Annotations.Add(throwsItem);
        var overrideItem = new AnnotationItem { TypeIndex = 11 };
        var overrideSet = new AnnotationSet();
        overrideSet.Annotations.Add(overrideItem);

        var fieldNotNull = new AnnotationItem { TypeIndex = 4 };
        var fieldSet = new AnnotationSet();
        fieldSet.Annotations.Add(fieldNotNull);

        var parameterNotNull = new AnnotationItem { TypeIndex = 4 };
        var parameterSet = new AnnotationSet();
        parameterSet.Annotations.Add(parameterNotNull);

        var directory = new AnnotationsDirectory { ClassAnnotations = classSet };
        directory.FieldAnnotations.Add(new FieldAnnotation { FieldIndex = 0, Annotations = fieldSet });
        directory.MethodAnnotations.Add(new MethodAnnotation { MethodIndex = 0, Annotations = methodSet });
        directory.MethodAnnotations.Add(new MethodAnnotation { MethodIndex = 1, Annotations = overrideSet });
        var parameterRow = new ParameterAnnotation { MethodIndex = 1 };
        parameterRow.Parameters.Sets.Add(parameterSet);
        directory.ParameterAnnotations.Add(parameterRow);

        var cls = new ClassDefinition
        {
            TypeIndex = 0,
            AccessFlags = AccessFlags.Public,
            SuperclassIndex = 1,
            Annotations = directory
        };
        cls.StaticFields.Add(new EncodedField { FieldIndex = 0, AccessFlags = AccessFlags.Public | AccessFlags.Static });
        cls.StaticValues = [EncodedValue.Int(5)];
        cls.DirectMethods.Add(new EncodedMethod { MethodIndex = 0, AccessFlags = AccessFlags.Public, Code = null });
        cls.DirectMethods.Add(new EncodedMethod { MethodIndex = 1, AccessFlags = AccessFlags.Public, Code = null });
        dex.Classes.Add(cls);
        return dex;
    }

    private static DexFile BuildStaticValueDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Statics;",
            "Ljava/lang/Object;",
            "V",
            "[I",
            "arr",
            "Lcom/example/EnumHolder;",
            "A",
            "Lcom/example/FieldHolder;",
            "CONST",
            "Lcom/example/MethodHolder;",
            "target",
            "enumValue",
            "fieldValue",
            "methodValue",
            "bad",
            "()V",
            "Lcom/example/Marker;",
            "name",
            "hi",
            "annotationValue"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Statics;",
            "Ljava/lang/Object;",
            "V",
            "[I",
            "Lcom/example/EnumHolder;",
            "Lcom/example/FieldHolder;",
            "Lcom/example/MethodHolder;",
            "Ljava/lang/String;",
            "Lcom/example/Marker;"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 2, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 6, ProtoIndex = 0, NameIndex = 10 });
        dex.Fields.Add(new FieldId { ClassIndex = 4, TypeIndex = 4, NameIndex = 6 });
        dex.Fields.Add(new FieldId { ClassIndex = 5, TypeIndex = 7, NameIndex = 8 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 3, NameIndex = 4 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 4, NameIndex = 11 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 7, NameIndex = 12 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 1, NameIndex = 13 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 1, NameIndex = 19 });
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 1, NameIndex = 14 });

        var marker = new AnnotationItem { TypeIndex = 8 };
        marker.Elements.Add(new AnnotationElement { NameIndex = 17, Value = EncodedValue.String(18) });

        var cls = new ClassDefinition
        {
            TypeIndex = 0,
            AccessFlags = AccessFlags.Public,
            SuperclassIndex = 1
        };
        for (var fieldIndex = 2; fieldIndex <= 7; fieldIndex++)
        {
            cls.StaticFields.Add(new EncodedField { FieldIndex = fieldIndex, AccessFlags = AccessFlags.Public | AccessFlags.Static });
        }

        cls.StaticValues =
        [
            EncodedValue.Array(EncodedValue.Int(1), EncodedValue.Int(2)),
            EncodedValue.Enum(0),
            EncodedValue.Field(1),
            EncodedValue.Method(0),
            EncodedValue.Annotation(marker),
            new EncodedValue(EncodedValueType.MethodType, 0)
        ];
        dex.Classes.Add(cls);
        return dex;
    }
}