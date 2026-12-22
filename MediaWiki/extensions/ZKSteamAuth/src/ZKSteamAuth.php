<?php
/**
 * ZKSteamAuth - PluggableAuth 7 plugin: "Log in with Steam" for the Zero-K wiki.
 *
 * Port of the Zero-K-modified SteamAuth extension (Banakin, modified by Histidine)
 * from the PluggableAuth 5 API to PluggableAuth 7 / MediaWiki 1.47.
 *
 * Flow: redirect to Steam OpenID -> validate the assertion with Steam ->
 * look up the Zero-K account linked to that Steam ID in the zero-k.info
 * SQL Server database -> log in as the wiki user with that account name.
 *
 * Changes from the original: parameterized SQL, strict Steam ID check,
 * sqlsrv_connect failure detection, no dynamic properties, no unused AppID branch.
 */

namespace MediaWiki\Extension\ZKSteamAuth;

use Exception;
use LightOpenID;
use MediaWiki\Config\Config;
use MediaWiki\Extension\PluggableAuth\PluggableAuth;
use MediaWiki\Http\HttpRequestFactory;
use MediaWiki\User\UserIdentity;
use MediaWiki\User\UserIdentityLookup;

class ZKSteamAuth extends PluggableAuth {

	private const STEAM_OPENID = 'https://steamcommunity.com/openid/?l=english';
	private const CLAIMED_ID_PATTERN = '#^https://steamcommunity\.com/openid/id/(7656119[0-9]{10})/?$#';

	public function __construct(
		private Config $mainConfig,
		private UserIdentityLookup $userIdentityLookup,
		private HttpRequestFactory $httpRequestFactory
	) {
	}

	public function authenticate(
		?int &$id,
		?string &$username,
		?string &$realname,
		?string &$email,
		?string &$errorMessage
	): bool {
		try {
			$openid = new LightOpenID( $this->mainConfig->get( 'CanonicalServer' ) );

			if ( !$openid->mode ) {
				// First call: send the user to Steam. LightOpenID returns them to this same URL.
				$openid->identity = self::STEAM_OPENID;
				header( 'Location: ' . $openid->authUrl() );
				exit;
			}
			if ( $openid->mode === 'cancel' ) {
				$errorMessage = 'Steam login was cancelled.';
				return false;
			}
			if ( !$openid->validate() ) {
				$errorMessage = 'Steam login could not be verified.';
				return false;
			}
			if ( !preg_match( self::CLAIMED_ID_PATTERN, (string)$openid->identity, $m ) ) {
				$this->getLogger()->warning( 'Unexpected Steam claimed ID: ' . $openid->identity );
				$errorMessage = 'Steam login returned an unexpected identity.';
				return false;
			}
			$steamId = $m[1];

			$accountName = $this->findZeroKAccountName( $steamId );
			if ( $accountName === null ) {
				$errorMessage = wfMessage( 'zksteamauth-no-account' )->text();
				return false;
			}

			$username = $accountName;
			$realname = $this->getSteamPersonaName( $steamId ) ?? $accountName;

			$existing = $this->userIdentityLookup->getUserIdentityByName( $username );
			if ( $existing && $existing->isRegistered() ) {
				$id = $existing->getId();
			}
			return true;
		} catch ( Exception $e ) {
			$this->getLogger()->error( 'ZKSteamAuth: ' . $e->getMessage() );
			$errorMessage = 'Steam login failed due to a server error.';
			return false;
		}
	}

	/**
	 * Returns the Zero-K account name linked to the Steam ID, or null.
	 */
	private function findZeroKAccountName( string $steamId ): ?string {
		$g = $GLOBALS;
		foreach ( [ 'wgMsSqlAuth_Host', 'wgMsSqlAuth_Database', 'wgMsSqlAuth_Table',
			'wgMsSqlAuth_LoginField', 'wgMsSqlAuth_SteamIDField' ] as $var ) {
			if ( empty( $g[$var] ) ) {
				throw new Exception( "Missing setting \$$var" );
			}
		}
		$connInfo = [
			'Database' => $g['wgMsSqlAuth_Database'],
			'CharacterSet' => 'UTF-8',
			'LoginTimeout' => 10,
		];
		if ( !empty( $g['wgMsSqlAuth_Username'] ) ) {
			$connInfo['UID'] = $g['wgMsSqlAuth_Username'];
			$connInfo['PWD'] = $g['wgMsSqlAuth_Password'] ?? '';
		}
		$db = sqlsrv_connect( $g['wgMsSqlAuth_Host'], $connInfo );
		if ( $db === false ) {
			throw new Exception( 'Cannot connect to Zero-K database: ' . print_r( sqlsrv_errors(), true ) );
		}
		try {
			// Identifiers come from LocalSettings (trusted); the Steam ID is a bound parameter.
			$table = $this->quoteIdentifier( $g['wgMsSqlAuth_Table'] );
			$nameCol = $this->quoteIdentifier( $g['wgMsSqlAuth_LoginField'] );
			$steamCol = $this->quoteIdentifier( $g['wgMsSqlAuth_SteamIDField'] );
			$stmt = sqlsrv_query( $db, "SELECT TOP 1 $nameCol AS Name FROM $table WHERE $steamCol = ?", [ $steamId ] );
			if ( $stmt === false ) {
				throw new Exception( 'Zero-K account query failed: ' . print_r( sqlsrv_errors(), true ) );
			}
			$row = sqlsrv_fetch_array( $stmt, SQLSRV_FETCH_ASSOC );
			sqlsrv_free_stmt( $stmt );
			return ( $row && isset( $row['Name'] ) && $row['Name'] !== '' ) ? (string)$row['Name'] : null;
		} finally {
			sqlsrv_close( $db );
		}
	}

	private function quoteIdentifier( string $name ): string {
		return '[' . str_replace( ']', ']]', $name ) . ']';
	}

	private function getSteamPersonaName( string $steamId ): ?string {
		$key = $this->mainConfig->get( 'SteamAuth_Key' );
		if ( !$key ) {
			return null;
		}
		$url = 'https://api.steampowered.com/ISteamUser/GetPlayerSummaries/v0002/?'
			. http_build_query( [ 'key' => $key, 'steamids' => $steamId, 'format' => 'json' ] );
		$json = $this->httpRequestFactory->get( $url, [ 'timeout' => 10 ], __METHOD__ );
		if ( $json === null ) {
			return null;
		}
		$data = json_decode( $json, true );
		$name = $data['response']['players'][0]['personaname'] ?? null;
		return is_string( $name ) && $name !== '' ? $name : null;
	}

	public function deauthenticate( UserIdentity &$user ): void {
	}

	public function saveExtraAttributes( int $id ): void {
	}
}
