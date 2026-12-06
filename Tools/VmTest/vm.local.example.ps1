# Copy to vm.local.ps1 (untracked) to drive VMware Workstation VMs through vmrun. vm.ps1 dot-sources it.
#   Vmx    = the VM's .vmx file
#   User   = the guest Windows account (logged on to the visible desktop)
#   Pass   = its password
#   VmPass = the VM's encryption password (VMs with a virtual TPM, as Windows 11 needs, are encrypted); '' if none
$script:vmware['win11'] = @{ Vmx = 'C:\Users\<you>\Documents\Virtual Machines\Win11\Win11.vmx'; User = '<user>'; Pass = '<password>'; VmPass = '<password>' }
# $script:vmrun = 'C:\Program Files (x86)\VMware\VMware Workstation\vmrun.exe'   # found automatically if VMware is running
