#ifndef SPLC_NATIVE_SECURITY_H
#define SPLC_NATIVE_SECURITY_H

#include <stdint.h>

#ifdef SPLC_NATIVE_EXPORTS
#define SPLC_API __declspec(dllexport)
#else
#define SPLC_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define SPLC_ERR_OK              0
#define SPLC_ERR_INVALID_ARG    -1
#define SPLC_ERR_TAMPER         -2
#define SPLC_ERR_BAD_CERT       -3
#define SPLC_ERR_BAD_SIG        -4
#define SPLC_ERR_REKEY_REQUIRED -5
#define SPLC_ERR_AUTH_FAIL      -6
#define SPLC_ERR_REPLAY         -7
#define SPLC_ERR_CRYPTO_FAIL    -8

SPLC_API int32_t __cdecl splc_sec_check_integrity(uint32_t flags);
SPLC_API int32_t __cdecl splc_sec_create_session(void** out_handle, uint32_t flags);
SPLC_API int32_t __cdecl splc_sec_build_handshake_req(
    void* handle,
    const uint8_t* vendor_secret32,
    uint8_t* out_req92,
    int32_t* out_written);
SPLC_API int32_t __cdecl splc_sec_verify_handshake_resp(
    void* handle,
    const uint8_t* root_ca_pub64,
    const uint8_t* cert144,
    int32_t cert_len,
    const uint8_t* resp148,
    int32_t resp_len,
    uint8_t* out_status_code);
SPLC_API int32_t __cdecl splc_sec_encrypt_frame(
    void* handle,
    const uint8_t* plaintext,
    int32_t plain_len,
    uint8_t* out_frame,
    int32_t* in_out_len);
SPLC_API int32_t __cdecl splc_sec_decrypt_frame(
    void* handle,
    const uint8_t* in_frame,
    int32_t in_len,
    uint8_t* out_plain,
    int32_t* in_out_len);
SPLC_API int32_t __cdecl splc_sec_get_session_info(
    void* handle,
    uint32_t* out_session_id,
    uint64_t* out_tx_counter,
    uint64_t* out_expected_rx_counter);
SPLC_API int32_t __cdecl splc_sec_destroy_session(void* handle);

#ifdef __cplusplus
}
#endif

#endif // SPLC_NATIVE_SECURITY_H
