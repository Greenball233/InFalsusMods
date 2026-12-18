using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.Runtime;
using Il2CppInterop.Runtime.Runtime.VersionSpecific.MethodInfo;
using Il2CppInterop.Runtime.Startup;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using EmitILGenerator = System.Reflection.Emit.ILGenerator;
using EmitLabel = System.Reflection.Emit.Label;
using EmitLocalBuilder = System.Reflection.Emit.LocalBuilder;
using EmitOpCode = System.Reflection.Emit.OpCode;
using EmitOpCodes = System.Reflection.Emit.OpCodes;

namespace InFalsusConsole.Input;

/// <summary>
///     HarmonyX's stock IL2CPP patcher (Il2CppInterop.HarmonySupport 1.5.3) cannot marshal
///     a byref to an IL2CPP value type (for example <c>ref InputEvent</c>), because
///     Il2CppInterop exposes value types as classes while the native ABI passes a pointer to
///     the raw struct. This is a copy of Il2CppDetourMethodPatcher that boxes that one
///     parameter shape before invoking the managed wrapper and copies it back afterwards.
/// </summary>
internal sealed class InputEventHarmonyPatcher : MethodPatcher
{
    private static readonly Dictionary<Type, EmitOpCode> StIndOpcodes = new()
    {
        [typeof(byte)] = EmitOpCodes.Stind_I1,
        [typeof(sbyte)] = EmitOpCodes.Stind_I1,
        [typeof(bool)] = EmitOpCodes.Stind_I1,
        [typeof(short)] = EmitOpCodes.Stind_I2,
        [typeof(ushort)] = EmitOpCodes.Stind_I2,
        [typeof(int)] = EmitOpCodes.Stind_I4,
        [typeof(uint)] = EmitOpCodes.Stind_I4,
        [typeof(long)] = EmitOpCodes.Stind_I8,
        [typeof(ulong)] = EmitOpCodes.Stind_I8,
        [typeof(float)] = EmitOpCodes.Stind_R4,
        [typeof(double)] = EmitOpCodes.Stind_R8,
    };

    private static readonly MethodInfo Il2CppValueBoxMethod =
        AccessTools.Method(typeof(IL2CPP), "il2cpp_value_box");

    private static readonly MethodInfo Il2CppObjectUnboxMethod =
        AccessTools.Method(typeof(IL2CPP), "il2cpp_object_unbox");

    private static readonly MethodInfo Il2CppObjectBaseToPtrNotNullMethod =
        AccessTools.Method(typeof(IL2CPP), "Il2CppObjectBaseToPtrNotNull");

    private static readonly MethodInfo CopyMemoryMethod =
        AccessTools.Method(typeof(InputEventHarmonyPatcher), nameof(CopyMemory));

    private static readonly MethodInfo ReportExceptionMethod =
        AccessTools.Method(typeof(InputEventHarmonyPatcher), nameof(ReportException));

    private static readonly List<object> DelegateCache = new();
    private static readonly Dictionary<int, Type> FixedSizeStructCache = new();

    private static System.Reflection.Emit.AssemblyBuilder _fixedStructAssembly;
    private static System.Reflection.Emit.ModuleBuilder _fixedStructModuleBuilder;

    private readonly INativeMethodInfoStruct _modifiedNativeMethodInfo;
    private readonly INativeMethodInfoStruct _originalNativeMethodInfo;
    private IDetour _nativeDetour;

    internal bool IsValid { get; }

    internal unsafe InputEventHarmonyPatcher(MethodBase original) : base(original)
    {
        try
        {
            RuntimeHelpers.RunClassConstructor(original.DeclaringType.TypeHandle);
            FieldInfo methodInfoField =
                Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(original);
            if (methodInfoField == null)
            {
                if (Il2CppInteropUtils.GetIl2CppFieldInfoPointerFieldForGeneratedFieldAccessor(original) != null)
                {
                    throw new InvalidOperationException(
                        "The target is a field accessor and cannot be patched.");
                }

                throw new InvalidOperationException(
                    "The target has no IL2CPP NativeMethodInfoPtr field.");
            }

            _originalNativeMethodInfo = UnityVersionHandler.Wrap(
                (Il2CppMethodInfo*)(void*)(IntPtr)methodInfoField.GetValue(null));
            _modifiedNativeMethodInfo = UnityVersionHandler.NewMethod();
            Buffer.MemoryCopy(
                _originalNativeMethodInfo.Pointer.ToPointer(),
                _modifiedNativeMethodInfo.Pointer.ToPointer(),
                UnityVersionHandler.MethodSize(),
                UnityVersionHandler.MethodSize());
            IsValid = true;
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogWarning("Custom input Harmony patcher unavailable: " + ex.Message);
        }
    }

    public override DynamicMethodDefinition PrepareOriginal()
    {
        return null;
    }

    public override DynamicMethodDefinition CopyOriginal()
    {
        DynamicMethodDefinition definition = new(Original);
        definition.Definition.Name = "UnhollowedWrapper_" + definition.Definition.Name;

        ILCursor cursor = new(new ILContext(definition.Definition));
        if (cursor.TryGotoNext(
                x => x.MatchLdarg(0),
                x => x.MatchCall(typeof(IL2CPP), "Il2CppObjectBaseToPtr"),
                x => x.MatchLdsfld(out _),
                x => x.MatchCall(typeof(IL2CPP), "il2cpp_object_get_virtual_method")))
        {
            cursor.RemoveRange(4);
        }
        else
        {
            cursor.Goto(0)
                .GotoNext(x => x.MatchLdsfld(
                    Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(Original)))
                .Remove();
        }

        cursor.Emit(OpCodes.Ldc_I8, _modifiedNativeMethodInfo.Pointer.ToInt64())
            .Emit(OpCodes.Conv_I);
        return definition;
    }

    public override MethodBase DetourTo(MethodBase replacement)
    {
        if (_nativeDetour != null)
        {
            _modifiedNativeMethodInfo.MethodPointer = _originalNativeMethodInfo.MethodPointer;
            _nativeDetour.Dispose();
        }

        DynamicMethodDefinition definition = CopyOriginal();
        HarmonyManipulator.Manipulate(
            definition.OriginalMethod,
            definition.OriginalMethod.GetPatchInfo(),
            new ILContext(definition.Definition));

        MethodInfo wrapper = definition.Generate();
        MethodInfo trampoline = GenerateNativeToManagedTrampoline(wrapper).Generate();
        Type delegateType = DelegateTypeFactory.instance.CreateDelegateType(
            trampoline, CallingConvention.Cdecl);
        Delegate callback = trampoline.CreateDelegate(delegateType);
        DelegateCache.Add(callback);

        _nativeDetour = Il2CppInteropRuntime.Instance.DetourProvider.Create(
            _originalNativeMethodInfo.MethodPointer, callback);
        _nativeDetour.Apply();
        _modifiedNativeMethodInfo.MethodPointer = _nativeDetour.OriginalTrampoline;
        return wrapper;
    }

    private static bool IsReturnBufferNeeded(int size)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return size != 1 && size != 4 && size != 8;
        }

        return Environment.Is64BitProcess ? size > 16 : true;
    }

    private unsafe DynamicMethodDefinition GenerateNativeToManagedTrampoline(
        MethodInfo targetManagedMethodInfo)
    {
        int extra = 0;
        Type returnedType = AccessTools.GetReturnedType(Original);
        Type returnType = NativeType(returnedType);
        int returnSize = IntPtr.Size;

        bool returnsValueType = returnedType.IsSubclassOf(typeof(ValueType));
        if (returnsValueType)
        {
            uint align = 0;
            returnSize = IL2CPP.il2cpp_class_value_size(
                Il2CppClassPointerStore.GetNativeClassPointer(returnedType), ref align);
        }

        bool returnBuffer = returnsValueType && IsReturnBufferNeeded(returnSize);
        if (returnBuffer)
        {
            returnType = typeof(IntPtr);
            extra++;
        }

        if (!Original.IsStatic)
        {
            extra++;
        }

        Type[] managedTypes = Original.GetParameters().Select(p => p.ParameterType).ToArray();
        Type[] nativeTypes = new Type[managedTypes.Length + extra + 1];

        if (returnBuffer)
        {
            nativeTypes[0] = typeof(IntPtr);
        }

        if (!Original.IsStatic)
        {
            nativeTypes[extra - 1] = typeof(IntPtr);
        }

        nativeTypes[^1] = typeof(Il2CppMethodInfo*);
        for (int i = 0; i < managedTypes.Length; i++)
        {
            nativeTypes[extra + i] = NativeType(managedTypes[i]);
        }

        DynamicMethodDefinition definition = new(
            "(il2cpp -> managed) " + Original.Name, returnType, nativeTypes);
        EmitILGenerator il = definition.GetILGenerator();
        il.BeginExceptionBlock();

        EmitLocalBuilder[] byRefLocals = new EmitLocalBuilder[managedTypes.Length];
        EmitLocalBuilder[] boxedLocals = new EmitLocalBuilder[managedTypes.Length];
        int[] boxedSizes = new int[managedTypes.Length];

        if (!Original.IsStatic)
        {
            EmitConvertArgumentToManaged(il, extra - 1, Original.DeclaringType,
                out _, out _, out _);
        }

        for (int i = 0; i < managedTypes.Length; i++)
        {
            EmitConvertArgumentToManaged(il, extra + i, managedTypes[i],
                out byRefLocals[i], out boxedLocals[i], out boxedSizes[i]);
        }

        il.Emit(EmitOpCodes.Call, targetManagedMethodInfo);

        EmitLocalBuilder resultLocal = null;
        if (returnedType != typeof(void))
        {
            resultLocal = il.DeclareLocal(returnedType);
            il.Emit(EmitOpCodes.Stloc, resultLocal);
        }

        for (int i = 0; i < managedTypes.Length; i++)
        {
            if (boxedSizes[i] > 0)
            {
                // Copy the (possibly modified) boxed value back into the caller's struct.
                // Resolve the boxed pointer through the wrapper's GC handle, because a GC
                // during the managed callback may have moved the boxed object.
                il.Emit(EmitOpCodes.Ldloc, boxedLocals[i]);
                il.Emit(EmitOpCodes.Call, Il2CppObjectBaseToPtrNotNullMethod);
                il.Emit(EmitOpCodes.Call, Il2CppObjectUnboxMethod);
                il.Emit(EmitOpCodes.Ldarg_S, (byte)(extra + i));
                il.Emit(EmitOpCodes.Ldc_I4, boxedSizes[i]);
                il.Emit(EmitOpCodes.Call, CopyMemoryMethod);
            }
            else if (byRefLocals[i] != null)
            {
                il.Emit(EmitOpCodes.Ldarg_S, (byte)(extra + i));
                il.Emit(EmitOpCodes.Ldloc, byRefLocals[i]);
                Type elementType = managedTypes[i].GetElementType();
                EmitConvertManagedTypeToIL2CPP(il, elementType);
                il.Emit(StIndOpcodes.TryGetValue(elementType, out EmitOpCode opCode)
                    ? opCode
                    : EmitOpCodes.Stind_I);
            }
        }

        il.BeginCatchBlock(typeof(Exception));
        il.Emit(EmitOpCodes.Call, ReportExceptionMethod);
        il.EndExceptionBlock();

        if (resultLocal != null)
        {
            if (returnBuffer)
            {
                il.Emit(EmitOpCodes.Ldarg_0);
                il.Emit(EmitOpCodes.Ldloc, resultLocal);
                il.Emit(EmitOpCodes.Call, Il2CppObjectBaseToPtrNotNullMethod);
                EmitUnbox(il);
                il.Emit(EmitOpCodes.Ldc_I4, returnSize);
                il.Emit(EmitOpCodes.Cpblk);
                il.Emit(EmitOpCodes.Ldarg_0);
            }
            else
            {
                il.Emit(EmitOpCodes.Ldloc, resultLocal);
                EmitConvertManagedTypeToIL2CPP(il, returnedType);
            }
        }

        il.Emit(EmitOpCodes.Ret);
        return definition;
    }

    private static unsafe void EmitUnbox(EmitILGenerator il)
    {
        il.Emit(EmitOpCodes.Ldc_I4_2);
        il.Emit(EmitOpCodes.Conv_I);
        il.Emit(EmitOpCodes.Sizeof, typeof(void*));
        il.Emit(EmitOpCodes.Mul);
        il.Emit(EmitOpCodes.Add);
    }

    private static void ReportException(Exception ex)
    {
        Plugin.Logger?.LogError("During input native->managed Harmony trampoline: " + ex);
    }

    private static unsafe void CopyMemory(IntPtr source, IntPtr destination, int size)
    {
        Buffer.MemoryCopy(source.ToPointer(), destination.ToPointer(), size, size);
    }

    private static void EmitConvertManagedTypeToIL2CPP(EmitILGenerator il, Type type)
    {
        if (type == typeof(string))
        {
            il.Emit(EmitOpCodes.Call,
                AccessTools.Method(typeof(IL2CPP), "ManagedStringToIl2Cpp"));
        }
        else if (!type.IsValueType && type.IsSubclassOf(typeof(Il2CppObjectBase)))
        {
            il.Emit(EmitOpCodes.Call,
                AccessTools.Method(typeof(IL2CPP), "Il2CppObjectBaseToPtr"));
        }
    }

    private static void EmitConvertArgumentToManaged(
        EmitILGenerator il,
        int argIndex,
        Type managedParamType,
        out EmitLocalBuilder byRefLocal,
        out EmitLocalBuilder boxedLocal,
        out int boxedSize)
    {
        byRefLocal = null;
        boxedLocal = null;
        boxedSize = 0;

        Type elementType = managedParamType.IsByRef ? managedParamType.GetElementType() : null;
        if (elementType != null && IsBoxedValueType(elementType))
        {
            RuntimeHelpers.RunClassConstructor(elementType.TypeHandle);
            IntPtr nativeClassPointer = Il2CppClassPointerStore.GetNativeClassPointer(elementType);
            uint align = 0;
            boxedSize = IL2CPP.il2cpp_class_value_size(nativeClassPointer, ref align);

            // il2cpp_value_box(class, nativeStructPtr)
            il.Emit(EmitOpCodes.Ldc_I8, nativeClassPointer.ToInt64());
            il.Emit(EmitOpCodes.Conv_I);
            il.Emit(EmitOpCodes.Ldarg_S, (byte)argIndex);
            il.Emit(EmitOpCodes.Call, Il2CppValueBoxMethod);

            EmitLocalBuilder boxedPointer = il.DeclareLocal(typeof(IntPtr));
            il.Emit(EmitOpCodes.Stloc, boxedPointer);

            // Wrap the boxed object in its Il2CppInterop class and pass it as ref T.
            ConstructorInfo constructor = elementType.GetConstructor(new[] { typeof(IntPtr) })
                ?? throw new MissingMethodException(elementType.FullName, ".ctor(IntPtr)");
            il.Emit(EmitOpCodes.Ldloc, boxedPointer);
            il.Emit(EmitOpCodes.Newobj, constructor);
            boxedLocal = il.DeclareLocal(elementType);
            il.Emit(EmitOpCodes.Stloc, boxedLocal);
            il.Emit(EmitOpCodes.Ldloca, boxedLocal);
            return;
        }

        if (managedParamType.IsSubclassOf(typeof(ValueType)))
        {
            unsafe
            {
                IntPtr nativeClassPointer =
                    Il2CppClassPointerStore.GetNativeClassPointer(managedParamType);
                if (managedParamType.IsGenericType &&
                    managedParamType.GetGenericTypeDefinition().FullName == "Il2CppSystem.Nullable`1")
                {
                    uint align = 0;
                    int size = IL2CPP.il2cpp_class_value_size(nativeClassPointer, ref align);
                    il.Emit(EmitOpCodes.Ldc_I8, nativeClassPointer.ToInt64());
                    il.Emit(EmitOpCodes.Conv_I);
                    il.Emit(EmitOpCodes.Call,
                        AccessTools.Method(typeof(IL2CPP), "il2cpp_object_new"));
                    EmitLocalBuilder box = il.DeclareLocal(typeof(IntPtr));
                    il.Emit(EmitOpCodes.Stloc, box);
                    il.Emit(Environment.Is64BitProcess ? EmitOpCodes.Ldarg : EmitOpCodes.Ldarga_S,
                        argIndex);
                    il.Emit(EmitOpCodes.Ldloc, box);
                    il.Emit(EmitOpCodes.Call,
                        AccessTools.Method(typeof(IL2CPP), "il2cpp_object_unbox"));
                    il.Emit(EmitOpCodes.Ldc_I4, size);
                    il.Emit(EmitOpCodes.Call, CopyMemoryMethod);
                    il.Emit(EmitOpCodes.Ldloc, box);
                }
                else
                {
                    il.Emit(EmitOpCodes.Ldc_I8, nativeClassPointer.ToInt64());
                    il.Emit(EmitOpCodes.Conv_I);
                    il.Emit(Environment.Is64BitProcess ? EmitOpCodes.Ldarg : EmitOpCodes.Ldarga_S,
                        argIndex);
                    il.Emit(EmitOpCodes.Call, Il2CppValueBoxMethod);
                }
            }
        }
        else
        {
            il.Emit(EmitOpCodes.Ldarg_S, (byte)argIndex);
        }

        if (managedParamType.IsValueType)
        {
            return;
        }

        if (managedParamType.IsByRef)
        {
            Type referencedType = managedParamType.GetElementType();
            if (!referencedType.IsValueType)
            {
                byRefLocal = il.DeclareLocal(referencedType);
                il.Emit(EmitOpCodes.Ldind_I);
                EmitHandleTypeConversion(il, referencedType);
                il.Emit(EmitOpCodes.Stloc, byRefLocal);
                il.Emit(EmitOpCodes.Ldloca, byRefLocal);
            }
        }
        else
        {
            EmitHandleTypeConversion(il, managedParamType);
        }
    }

    private static void EmitHandleTypeConversion(EmitILGenerator il, Type originalType)
    {
        if (originalType == typeof(string))
        {
            il.Emit(EmitOpCodes.Call,
                AccessTools.Method(typeof(IL2CPP), "Il2CppStringToManaged"));
        }
        else if (originalType.IsSubclassOf(typeof(Il2CppObjectBase)))
        {
            EmitCreateIl2CppObject(il, originalType);
        }
    }

    private static void EmitCreateIl2CppObject(EmitILGenerator il, Type originalType)
    {
        EmitLabel isNull = il.DefineLabel();
        EmitLabel done = il.DefineLabel();

        il.Emit(EmitOpCodes.Dup);
        il.Emit(EmitOpCodes.Brtrue_S, isNull);
        il.Emit(EmitOpCodes.Pop);
        il.Emit(EmitOpCodes.Ldnull);
        il.Emit(EmitOpCodes.Br_S, done);

        il.MarkLabel(isNull);
        il.Emit(EmitOpCodes.Call,
            AccessTools.Method(typeof(Il2CppObjectPool), "Get").MakeGenericMethod(originalType));
        il.MarkLabel(done);
    }

    private static bool IsBoxedValueType(Type type)
    {
        return typeof(Il2CppSystem.ValueType).IsAssignableFrom(type);
    }

    private static Type NativeType(Type managedType)
    {
        if (managedType.IsByRef)
        {
            Type elementType = managedType.GetElementType();
            if (elementType == typeof(bool))
            {
                return typeof(byte).MakeByRefType();
            }

            if (IsBoxedValueType(elementType))
            {
                return typeof(IntPtr);
            }

            if (elementType == typeof(string) || elementType.IsSubclassOf(typeof(Il2CppObjectBase)))
            {
                return typeof(IntPtr*);
            }
        }
        else
        {
            if (managedType.IsSubclassOf(typeof(ValueType)) && !Environment.Is64BitProcess)
            {
                uint align = 0;
                return GetFixedSizeStructType(
                    IL2CPP.il2cpp_class_value_size(
                        Il2CppClassPointerStore.GetNativeClassPointer(managedType), ref align));
            }

            if (managedType == typeof(string) || managedType.IsSubclassOf(typeof(Il2CppObjectBase)))
            {
                return typeof(IntPtr);
            }

            if (managedType == typeof(bool))
            {
                return typeof(byte);
            }
        }

        return managedType;
    }

    private static Type GetFixedSizeStructType(int size)
    {
        if (FixedSizeStructCache.TryGetValue(size, out Type cached))
        {
            return cached;
        }

        _fixedStructAssembly ??= System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("InputHarmonyFixedSizeStructAssembly"),
            System.Reflection.Emit.AssemblyBuilderAccess.Run);
        _fixedStructModuleBuilder ??= _fixedStructAssembly.DefineDynamicModule(
            "InputHarmonyFixedSizeStructModule");

        Type type = _fixedStructModuleBuilder.DefineType(
            "InputHarmonyFixedSizeStruct_" + size + "b",
            TypeAttributes.ExplicitLayout,
            typeof(ValueType),
            size).CreateType();
        FixedSizeStructCache[size] = type;
        return type;
    }
}
