using System.Runtime.InteropServices;
using Search=System.Runtime.InteropServices.DefaultDllImportSearchPathsAttribute;

namespace ByteBridge;

// Windows x64 only. All Vulkan handles are pointer-sized on this ABI.
// The loader comes from the system directory, never an adjacent download.
internal static unsafe class VulkanNative {
    const string Library="vulkan-1.dll";
    const DllImportSearchPath SystemDir=DllImportSearchPath.System32;
    [StructLayout(LayoutKind.Sequential)] internal struct AppInfo { public uint Type; public nint Next,Name; public uint Version; public nint Engine; public uint EngineVersion,Api; }
    [StructLayout(LayoutKind.Sequential)] internal struct InstanceInfo { public uint Type; public nint Next; public uint Flags; public AppInfo* App; public uint Layers; public nint LayerNames; public uint Extensions; public nint ExtensionNames; }
    [StructLayout(LayoutKind.Sequential)] internal struct Identity {
        public uint Type; public nint Next; public fixed byte Uuids[32]; public long Luid; public uint NodeMask,Valid;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Properties {
        public uint Type; public Identity* Next;
        public uint Api,Driver,Vendor,Device,Kind;
        // The rest of VkPhysicalDeviceProperties is not interpreted.
        public fixed byte Tail[1024];
    }
    [StructLayout(LayoutKind.Sequential)] internal struct QueueFamily { public uint Flags,Count,TimestampBits,Width,Height,Depth; }
    [StructLayout(LayoutKind.Sequential)] internal struct QueueInfo { public uint Type; public nint Next; public uint Flags,Family,Count; public float* Priorities; }
    [StructLayout(LayoutKind.Sequential)] internal struct DeviceInfo {
        public uint Type; public nint Next; public uint Flags,QueueCount; public QueueInfo* Queues;
        public uint Layers; public nint LayerNames; public uint Extensions; public nint ExtensionNames,Features;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct BufferInfo {
        public uint Type; public nint Next; public uint Flags; public ulong Size; public uint Usage,Sharing,Families; public nint Indices;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct MemoryRequirements { public ulong Size,Alignment; public uint TypeBits; }
    [StructLayout(LayoutKind.Sequential)] internal struct MemoryProperties { public uint Count; public fixed uint Types[64]; public uint HeapCount; public fixed byte Heaps[256]; }
    [StructLayout(LayoutKind.Sequential)] internal struct AllocationInfo { public uint Type; public nint Next; public ulong Size; public uint Index; }
    [StructLayout(LayoutKind.Sequential)] internal struct Binding { public uint Index,Kind,Count,Stages; public nint Samplers; }
    [StructLayout(LayoutKind.Sequential)] internal struct SetLayoutInfo { public uint Type; public nint Next; public uint Flags,Count; public Binding* Bindings; }
    [StructLayout(LayoutKind.Sequential)] internal struct LayoutInfo { public uint Type; public nint Next; public uint Flags,Count; public nint* Layouts; public uint PushCount; public nint Ranges; }
    [StructLayout(LayoutKind.Sequential)] internal struct ShaderInfo { public uint Type; public nint Next; public uint Flags; public nuint Size; public uint* Code; }
    [StructLayout(LayoutKind.Sequential)] internal struct StageInfo { public uint Type; public nint Next; public uint Flags,Stage; public nint Module; public byte* Name; public nint Specialization; }
    [StructLayout(LayoutKind.Sequential)] internal struct PipelineInfo { public uint Type; public nint Next; public uint Flags; public StageInfo Stage; public nint Layout,Base; public int Index; }
    [StructLayout(LayoutKind.Sequential)] internal struct PoolSize { public uint Kind,Count; }
    [StructLayout(LayoutKind.Sequential)] internal struct PoolInfo { public uint Type; public nint Next; public uint Flags,MaxSets,Count; public PoolSize* Sizes; }
    [StructLayout(LayoutKind.Sequential)] internal struct SetInfo { public uint Type; public nint Next,Pool; public uint Count; public nint* Layouts; }
    [StructLayout(LayoutKind.Sequential)] internal struct BufferRange { public nint Buffer; public ulong Offset,Range; }
    [StructLayout(LayoutKind.Sequential)] internal struct WriteInfo { public uint Type; public nint Next,Set; public uint Binding,Element,Count,Kind; public nint Images; public BufferRange* Buffers; public nint Views; }
    [StructLayout(LayoutKind.Sequential)] internal struct CommandPoolInfo { public uint Type; public nint Next; public uint Flags,Family; }
    [StructLayout(LayoutKind.Sequential)] internal struct CommandInfo { public uint Type; public nint Next,Pool; public uint Level,Count; }
    [StructLayout(LayoutKind.Sequential)] internal struct BeginInfo { public uint Type; public nint Next; public uint Flags; public nint Inheritance; }
    [StructLayout(LayoutKind.Sequential)] internal struct Barrier { public uint Type; public nint Next; public uint Source,Destination; }
    [StructLayout(LayoutKind.Sequential)] internal struct FenceInfo { public uint Type; public nint Next; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct SubmitInfo {
        public uint Type; public nint Next; public uint WaitCount; public nint WaitSemaphores,Stages;
        public uint CommandCount; public nint* Commands; public uint SignalCount; public nint SignalSemaphores;
    }

    [DllImport(Library),Search(SystemDir)] internal static extern int vkEnumerateInstanceVersion(out uint version);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateInstance(in InstanceInfo info,nint allocator,out nint instance);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyInstance(nint instance,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkEnumeratePhysicalDevices(nint instance,ref uint count,nint* devices);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkGetPhysicalDeviceProperties2(nint physical,Properties* properties);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkGetPhysicalDeviceQueueFamilyProperties(nint physical,ref uint count,QueueFamily* families);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkGetPhysicalDeviceMemoryProperties(nint physical,out MemoryProperties properties);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateDevice(nint physical,in DeviceInfo info,nint allocator,out nint device);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyDevice(nint device,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkGetDeviceQueue(nint device,uint family,uint index,out nint queue);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateBuffer(nint device,in BufferInfo info,nint allocator,out nint buffer);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyBuffer(nint device,nint buffer,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkGetBufferMemoryRequirements(nint device,nint buffer,out MemoryRequirements requirements);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkAllocateMemory(nint device,in AllocationInfo info,nint allocator,out nint memory);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkFreeMemory(nint device,nint memory,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkBindBufferMemory(nint device,nint buffer,nint memory,ulong offset);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkMapMemory(nint device,nint memory,ulong offset,ulong size,uint flags,out nint data);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkUnmapMemory(nint device,nint memory);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateDescriptorSetLayout(nint device,in SetLayoutInfo info,nint allocator,out nint layout);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyDescriptorSetLayout(nint device,nint layout,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateDescriptorPool(nint device,in PoolInfo info,nint allocator,out nint pool);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyDescriptorPool(nint device,nint pool,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkAllocateDescriptorSets(nint device,in SetInfo info,out nint set);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkUpdateDescriptorSets(nint device,uint count,in WriteInfo info,uint copies,nint copyInfo);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateShaderModule(nint device,in ShaderInfo info,nint allocator,out nint module);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyShaderModule(nint device,nint module,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreatePipelineLayout(nint device,in LayoutInfo info,nint allocator,out nint layout);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyPipelineLayout(nint device,nint layout,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateComputePipelines(nint device,nint cache,uint count,in PipelineInfo info,nint allocator,out nint pipeline);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyPipeline(nint device,nint pipeline,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateCommandPool(nint device,in CommandPoolInfo info,nint allocator,out nint pool);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyCommandPool(nint device,nint pool,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkAllocateCommandBuffers(nint device,in CommandInfo info,out nint command);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkBeginCommandBuffer(nint command,in BeginInfo info);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkCmdBindPipeline(nint command,uint bindPoint,nint pipeline);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkCmdBindDescriptorSets(nint command,uint bindPoint,nint layout,uint first,uint count,in nint set,uint offsets,nint offsetData);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkCmdDispatch(nint command,uint x,uint y,uint z);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkCmdPipelineBarrier(nint command,uint source,uint destination,uint flags,uint barriers,in Barrier barrier,uint buffers,nint bufferData,uint images,nint imageData);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkEndCommandBuffer(nint command);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkCreateFence(nint device,in FenceInfo info,nint allocator,out nint fence);
    [DllImport(Library),Search(SystemDir)] internal static extern void vkDestroyFence(nint device,nint fence,nint allocator);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkResetFences(nint device,uint count,in nint fence);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkQueueSubmit(nint queue,uint count,in SubmitInfo info,nint fence);
    [DllImport(Library),Search(SystemDir)] internal static extern int vkWaitForFences(nint device,uint count,in nint fence,uint waitAll,ulong timeout);
}
