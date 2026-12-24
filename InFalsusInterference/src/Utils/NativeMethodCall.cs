using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;

namespace InFalsusInterference.Utils;

/// <summary>
/// 直接调用 IL2CPP 原生方法，绕过 Harmony/Il2CppInterop 对 <c>ref</c> 值类型参数的封送问题。
///
/// 原生方法 ABI（x64）：
///   实例方法：self, arg0, arg1, ..., MethodInfo*
///   静态方法：arg0, arg1, ..., MethodInfo*
/// 其中 <c>ref T</c>（T 为值类型）在原生侧就是 <c>T*</c>，需要传入装箱值类型的数据指针。
///
/// 示例（<c>ResultsScene._GK(ref _oH)</c>）：
/// <code>
/// MethodInfo gk = AccessTools.Method(typeof(ResultsScene), nameof(ResultsScene._GK));
/// _oH context = ResultsScene._lO;
/// NativeMethodCall.InvokeStaticByRefValueVoid(gk, context);
/// // context 是装箱的 _oH，原生方法会直接修改它
/// ResultsScene._lO = context;
/// </code>
/// </summary>
internal static class NativeMethodCall
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void StaticByRefValueVoidDelegate(IntPtr valuePtr, IntPtr methodInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StaticByRefValueIntDelegate(IntPtr valuePtr, IntPtr methodInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool StaticByRefValueBoolDelegate(IntPtr valuePtr, IntPtr methodInfo);

    /// <summary>
    /// 从 Il2CppInterop 生成的 wrapper 方法取得原生 MethodInfo*。
    /// </summary>
    public static IntPtr GetMethodInfoPointer(MethodBase method)
    {
        if (method == null)
            throw new ArgumentNullException(nameof(method));

        FieldInfo field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method);
        if (field == null)
            throw new MissingFieldException(
                method.DeclaringType?.FullName ?? "?",
                $"NativeMethodInfoPtr for {method.Name}");

        object value = field.GetValue(null);
        IntPtr methodInfo = value is IntPtr ptr ? ptr : IntPtr.Zero;
        if (methodInfo == IntPtr.Zero)
            throw new InvalidOperationException(
                $"MethodInfo pointer for {method.DeclaringType?.FullName}.{method.Name} is null");

        return methodInfo;
    }

    /// <summary>
    /// 取得原生方法入口地址（MethodInfo.methodPointer 的第一个指针字段）。
    /// </summary>
    public static IntPtr GetFunctionPointer(MethodBase method)
    {
        IntPtr methodInfo = GetMethodInfoPointer(method);
        IntPtr functionPointer = Marshal.ReadIntPtr(methodInfo);
        if (functionPointer == IntPtr.Zero)
            throw new InvalidOperationException(
                $"Native function pointer for {method.DeclaringType?.FullName}.{method.Name} is null");

        return functionPointer;
    }

    /// <summary>
    /// 按自定义 delegate 的原生签名取得可调用委托。
    /// delegate 的最后一个参数必须是 <see cref="IntPtr"/>（MethodInfo*）。
    /// </summary>
    public static TDelegate CreateDelegate<TDelegate>(MethodBase method)
        where TDelegate : Delegate
    {
        IntPtr functionPointer = GetFunctionPointer(method);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(functionPointer);
    }

    /// <summary>
    /// 取得装箱 IL2CPP 值类型对象的数据区指针（等价于原生 <c>T*</c>）。
    /// </summary>
    public static IntPtr GetValueTypeDataPointer(Il2CppObjectBase boxedValueType)
    {
        if (boxedValueType == null)
            throw new ArgumentNullException(nameof(boxedValueType));

        IntPtr objectPointer = IL2CPP.Il2CppObjectBaseToPtrNotNull(boxedValueType);
        return IL2CPP.il2cpp_object_unbox(objectPointer);
    }

    /// <summary>
    /// 调用 <c>static void Foo(ref T)</c>，T 为值类型。
    /// </summary>
    public static void InvokeStaticByRefValueVoid(MethodBase method, Il2CppObjectBase boxedValueType)
    {
        StaticByRefValueVoidDelegate fn = CreateDelegate<StaticByRefValueVoidDelegate>(method);
        fn(GetValueTypeDataPointer(boxedValueType), GetMethodInfoPointer(method));
    }

    /// <summary>
    /// 调用 <c>static int Foo(ref T)</c>，T 为值类型。
    /// </summary>
    public static int InvokeStaticByRefValueInt(MethodBase method, Il2CppObjectBase boxedValueType)
    {
        StaticByRefValueIntDelegate fn = CreateDelegate<StaticByRefValueIntDelegate>(method);
        return fn(GetValueTypeDataPointer(boxedValueType), GetMethodInfoPointer(method));
    }

    /// <summary>
    /// 调用 <c>static bool Foo(ref T)</c>，T 为值类型。
    /// </summary>
    public static bool InvokeStaticByRefValueBool(MethodBase method, Il2CppObjectBase boxedValueType)
    {
        StaticByRefValueBoolDelegate fn = CreateDelegate<StaticByRefValueBoolDelegate>(method);
        return fn(GetValueTypeDataPointer(boxedValueType), GetMethodInfoPointer(method));
    }
}
