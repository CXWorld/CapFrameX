/* Creates a Vulkan instance as a game does, for install_test.py: what the loader makes of an installed
 * manifest. Prints the result; which layers came in which order says the loader's own log
 * (VK_LOADER_DEBUG=layer). Ends with 77 without a Vulkan loader or driver.
 */
#include <dlfcn.h>
#include <stdio.h>
#include <string.h>
#include <vulkan/vulkan_core.h>

int main(void)
{
    void *loader = dlopen("libvulkan.so.1", RTLD_NOW | RTLD_LOCAL);

    if (!loader) {
        puts("no Vulkan loader");
        return 77;
    }

    /* ISO C has no conversion from an object to a function pointer; POSIX promises the bits. */
    PFN_vkGetInstanceProcAddr get_instance_proc_addr;
    void *symbol = dlsym(loader, "vkGetInstanceProcAddr");
    memcpy(&get_instance_proc_addr, &symbol, sizeof symbol);

    const PFN_vkCreateInstance create =
        (PFN_vkCreateInstance)get_instance_proc_addr(VK_NULL_HANDLE, "vkCreateInstance");
    const VkApplicationInfo application = {
        .sType = VK_STRUCTURE_TYPE_APPLICATION_INFO,
        .pApplicationName = "vulkan_instance_test",
        .apiVersion = VK_API_VERSION_1_3,
    };
    const VkInstanceCreateInfo info = {
        .sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,
        .pApplicationInfo = &application,
    };
    VkInstance instance = VK_NULL_HANDLE;
    const VkResult result = create(&info, NULL, &instance);

    printf("vkCreateInstance %d\n", result);

    if (result == VK_ERROR_INCOMPATIBLE_DRIVER) return 77;
    if (result != VK_SUCCESS) return 1;

    const PFN_vkDestroyInstance destroy =
        (PFN_vkDestroyInstance)get_instance_proc_addr(instance, "vkDestroyInstance");
    destroy(instance, NULL);
    return 0;
}
